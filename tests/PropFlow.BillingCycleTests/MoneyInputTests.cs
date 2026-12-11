using PropFlow.Web.Client.Shared.Forms;
using PropFlow.Web.Client.Features.Finance.Services;
using PropFlow.Web.Client.Features.Finance.Components;
using Microsoft.AspNetCore.Components;
using System.Reflection;
using PropFlow.Web.Client.Features.Finance.Models;
using ResidentPaymentDialog = PropFlow.Web.Client.Features.Resident.Portal.Components.ResidentPaymentDialog;

namespace PropFlow.BillingCycleTests;

public sealed class MoneyInputTests
{
    [Theory]
    [InlineData("1.5")]
    [InlineData("1.00.000")]
    [InlineData("1,5")]
    [InlineData("abc")]
    [InlineData("")]
    public async Task Invalid_replacement_after_a_valid_amount_is_rejected_by_price_and_payment_fields(string text)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        decimal? price = null;
        var valid = false;
        var field = new FinanceNumberField();
        ParameterView.FromDictionary(new Dictionary<string, object?> {
            ["Label"] = "Đơn giá", ["Max"] = 999999999999999999m,
            ["ValueChanged"] = EventCallback.Factory.Create<decimal?>(this, value => price = value),
            ["ValidChanged"] = EventCallback.Factory.Create<bool>(this, value => valid = value)
        }).SetParameterProperties(field);
        var change = typeof(FinanceNumberField).GetMethod("Change", flags)!;
        await (Task)change.Invoke(field, ["1.000.000"])!;
        Assert.Equal(1_000_000m, price); Assert.True(valid);
        await (Task)change.Invoke(field, [text])!;
        Assert.Null(price); Assert.False(valid);

        var day = new DateOnly(2026, 12, 1);
        var collect = new CollectPaymentDialog();
        ParameterView.FromDictionary(new Dictionary<string, object?> {
            ["Invoice"] = new InvoiceBalance(Guid.NewGuid(), "INV-1", Guid.NewGuid(), day, day, day, day,
                1_000_000, 0, 1_000_000, "ISSUED", false, 0)
        }).SetParameterProperties(collect);
        var resident = new ResidentPaymentDialog();
        ParameterView.FromDictionary(new Dictionary<string, object?> {
            ["Invoice"] = new HouseholdInvoice(Guid.NewGuid(), "INV-1", "A01", "Cư dân thử", day, day,
                1_000_000, 0, 1_000_000)
        }).SetParameterProperties(resident);
        foreach (var component in new object[] { collect, resident })
        {
            var type = component.GetType();
            var edit = type.GetMethod("AmountChanged", flags)!;
            edit.Invoke(component, [new ChangeEventArgs { Value = "1.000.000" }]);
            Assert.Equal(1_000_000m, type.GetField("amount", flags)!.GetValue(component));
            edit.Invoke(component, [new ChangeEventArgs { Value = text }]);
            Assert.Equal(0m, type.GetField("amount", flags)!.GetValue(component));
            Assert.False(string.IsNullOrWhiteSpace((string?)type.GetField(type == typeof(CollectPaymentDialog) ? "amountError" : "error", flags)!.GetValue(component)));
        }
    }

    [Theory]
    [InlineData("4000000", "4.000.000")]
    [InlineData("400000000", "400.000.000")]
    public async Task Formatted_digit_prefixes_from_the_browser_preserve_the_exact_amount(string digits, string expected)
    {
        var field = new FinanceNumberField();
        decimal? amount = null;
        ParameterView.FromDictionary(new Dictionary<string, object?> {
            ["Label"] = "Đơn giá", ["Max"] = 999999999999999999m,
            ["ValueChanged"] = EventCallback.Factory.Create<decimal?>(this, value => amount = value)
        }).SetParameterProperties(field);
        var change = typeof(FinanceNumberField).GetMethod("Change", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var display = typeof(FinanceNumberField).GetProperty("DisplayValue", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var text = "";
        var prefix = "";
        foreach (var digit in digits)
        {
            prefix += digit;
            // Browser typing/caret behavior is covered by scripts/test-money-input.mjs.
            await (Task)change.Invoke(field, [PropFlowMoneyText.Format(decimal.Parse(prefix))])!;
            text = (string)display.GetValue(field)!;
            Assert.NotNull(amount);
        }
        Assert.Equal(expected, text);
        Assert.Equal(decimal.Parse(digits), amount);
    }

    [Theory]
    [InlineData("10000", "10.000", "10000")]
    [InlineData("100000", "100.000", "100000")]
    [InlineData("1.000.000", "1.000.000", "1000000")]
    [InlineData("999999999999999999", "999.999.999.999.999.999", "999999999999999999")]
    [InlineData("0", "0", "0")]
    public void Money_groups_digits_and_round_trips_to_exact_decimal(string input, string display, string expected)
    {
        Assert.Equal(display, PropFlowMoneyText.FormatInput(input));
        Assert.Null(FinanceInputValidation.Number(PropFlowMoneyText.Normalize(display), "Số tiền", 0, 999999999999999999m, 0, out var value));
        Assert.Equal(decimal.Parse(expected), value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1e3")]
    [InlineData("10.5")]
    [InlineData("10,5")]
    [InlineData("1..000")]
    [InlineData("1.00.000")]
    public void Invalid_money_is_not_silently_changed_into_another_amount(string input)
    {
        Assert.NotNull(FinanceInputValidation.Number(PropFlowMoneyText.Normalize(input), "Số tiền", 0, 999999999999999999m, 0, out var value));
        Assert.Null(value);
    }
}

