namespace Mosy_proekt_2.Services;

internal static class PhoneNumbers
{
    public static string LocalDigits(string? phone, string countryCode)
    {
        var raw = phone?.Trim() ?? string.Empty;
        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());
        if (raw.StartsWith('+') && digits.StartsWith(countryCode, StringComparison.Ordinal))
            return digits[countryCode.Length..];
        if (raw.StartsWith("00", StringComparison.Ordinal) && digits.StartsWith("00" + countryCode, StringComparison.Ordinal))
            return digits[(countryCode.Length + 2)..];
        if (countryCode == "998" && digits.Length == 12 && digits.StartsWith(countryCode, StringComparison.Ordinal))
            return digits[countryCode.Length..];
        return digits;
    }

    public static bool IsValid(string? phone, string code)
    {
        if (string.IsNullOrWhiteSpace(phone))
            return false;
        var raw = phone.Trim();
        if (raw.Skip(raw.StartsWith('+') ? 1 : 0).Any(c => !char.IsAsciiDigit(c) && c is not (' ' or '-' or '(' or ')')))
            return false;
        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());
        if (raw.StartsWith('+') && !digits.StartsWith(code, StringComparison.Ordinal))
            return false;
        if (raw.StartsWith("00", StringComparison.Ordinal) && !digits.StartsWith("00" + code, StringComparison.Ordinal))
            return false;
        var localDigits = LocalDigits(raw, code);
        return code == "998" ? localDigits.Length == 9 : localDigits.Length >= 7 && localDigits.Length + code.Length <= 15;
    }
}
