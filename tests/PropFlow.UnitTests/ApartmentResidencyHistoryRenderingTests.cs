using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PropFlow.Web.Client.Features.Apartment.Models;
using PropFlow.Web.Client.Features.Apartment.Pages;
using PropFlow.Web.Client.Features.Apartment.Services;
using PropFlow.Web.Client.Features.Facility.Services;
using PropFlow.Web.Client.Services.Api;
using PropFlow.Web.Client.Services.Authentication;
using PropFlow.Web.Client.Shared.Feedback;
using PropFlow.Web.Client.Shared.Services;

namespace PropFlow.UnitTests;

public sealed class ApartmentResidencyHistoryRenderingTests
{
    [Theory]
    [InlineData("SPOUSE", "Vợ/chồng")]
    [InlineData("CHILD", "Con")]
    [InlineData("PARENT", "Cha/mẹ")]
    [InlineData("SIBLING", "Anh/chị/em")]
    [InlineData("OTHER_RELATIVE", "Người thân khác")]
    [InlineData(null, "Chưa ghi nhận")]
    public async Task Ended_residency_displays_its_own_head_and_relationship(string? relationship, string label)
    {
        var now=new DateOnly(2026,12,9);
        var oldHead=new ResidentAssociationItem(Guid.NewGuid(),Guid.NewGuid(),"RES-OLD","Chủ hộ cũ","HOUSEHOLD_HEAD","OWNER_OCCUPIED",null,null,null,null,now.AddYears(-1),now.AddDays(-1),"ENDED");
        var newHead=new ResidentAssociationItem(Guid.NewGuid(),Guid.NewGuid(),"RES-NEW","Chủ hộ mới","HOUSEHOLD_HEAD","OWNER_OCCUPIED",null,null,null,null,now,null,"ACTIVE");
        var member=new ResidentAssociationItem(Guid.NewGuid(),Guid.NewGuid(),"RES-MEMBER","Fixture member","HOUSEHOLD_MEMBER","AUTHORIZED_OCCUPANT",oldHead.ResidencyId,oldHead.FullName,oldHead.ResidentCode,relationship,now.AddMonths(-1),now.AddDays(-1),"ENDED");
        var apartment=new ApartmentResponse(Guid.NewGuid(),"HGT-P01",2,Guid.NewGuid(),"Fixture",50,1,1,null,null,"ACTIVE",[],[],[newHead],[member,oldHead],[]);
        using var http=new HttpClient(new Transport(apartment)){BaseAddress=new("https://test.invalid/")};
        var api=new AuthenticatedApiClient(http,NullLogger<ApiClient>.Instance);
        await using var services=new ServiceCollection().AddLogging().AddSingleton(api).AddSingleton<ApiClient>(api)
            .AddSingleton<AuthSession>().AddSingleton<ToastService>().AddSingleton<NavigationManager,Navigation>()
            .AddSingleton<IApartmentApiClient,ApartmentApiClient>().AddSingleton<IBuildingApiClient,BuildingApiClient>()
            .AddSingleton<IDirectoryRealtimeClient,NoRealtime>().BuildServiceProvider();
        await using var renderer=new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>());
        var html=WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async()=>
            (await renderer.RenderComponentAsync<ApartmentDetail>(ParameterView.FromDictionary(new Dictionary<string,object?>{["Id"]=apartment.Id}))).ToHtmlString()));
        var start=html.IndexOf("Fixture member",StringComparison.Ordinal);
        Assert.True(start>=0);
        var end=html.IndexOf("</div></div>",start,StringComparison.Ordinal);
        var row=html[start..end];
        Assert.Contains("Chủ hộ tại thời điểm cư trú: Chủ hộ cũ (RES-OLD)",row);
        Assert.Contains("Quan hệ với chủ hộ: "+label,row);
        Assert.DoesNotContain("Chủ hộ mới",row);
        Assert.DoesNotContain("CHILD",row);
    }
    private sealed class Transport(ApartmentResponse apartment):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)=>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(apartment)});
    }
    private sealed class Navigation:NavigationManager
    {
        public Navigation()=>Initialize("https://test.invalid/","https://test.invalid/apartments/test");
        protected override void NavigateToCore(string uri,bool forceLoad) { }
    }
    private sealed class NoRealtime:IDirectoryRealtimeClient
    {
        public event Func<Task>? Changed { add { } remove { } }
        public Task EnsureStartedAsync()=>Task.CompletedTask;
    }
}
