using System.Reflection;
using PropFlow.Web.Client.Features.Resident.Management.Pages;
using PropFlow.Web.Client.Features.Resident.Shared.Models;

namespace PropFlow.UnitTests;

public sealed class DirectoryFormDraftTests
{
    [Fact]
    public void Resident_create_X_preserves_fields_and_cancel_discards_including_invalid_dates()
    {
        var page = new ResidentManagement();
        void Call(string method) => typeof(ResidentManagement).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
        FieldInfo Field(string name) => typeof(ResidentManagement).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
        Call("Open");
        var form = (CreateResidentRequest)Field("form").GetValue(page)!;
        form.FullName = "Nháp cư dân"; form.Email = "draft@example.invalid"; form.Note = "Không được mất";
        Field("dateOfBirthValid").SetValue(page, false);
        Call("Close"); Assert.False((bool)Field("creating").GetValue(page)!);
        Call("Open"); Assert.Same(form, Field("form").GetValue(page));
        Assert.Equal("Không được mất", form.Note); Assert.False((bool)Field("dateOfBirthValid").GetValue(page)!);
        Call("DiscardResidentDraft"); Call("Open");
        var fresh = (CreateResidentRequest)Field("form").GetValue(page)!;
        Assert.NotSame(form, fresh); Assert.True(string.IsNullOrEmpty(fresh.FullName)); Assert.Null(fresh.Email);
        Assert.True((bool)Field("dateOfBirthValid").GetValue(page)!);
    }
}
