using System.Globalization;
using System.Text.RegularExpressions;

namespace PropFlow.Web.Client.Shared.Forms;

public static class PropFlowMoneyText
{
    private static readonly NumberFormatInfo Vietnamese = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };

    public static string Format(decimal value) => value.ToString("N0", Vietnamese);

    public static string Normalize(string text)
    {
        text = text.Trim();
        return Regex.IsMatch(text, @"^-?[0-9]{1,3}(?:\.[0-9]{3})+$") ? text.Replace(".", "") : text;
    }

    public static string FormatInput(string text) =>
        decimal.TryParse(Normalize(text), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? Format(value) : text;

}
