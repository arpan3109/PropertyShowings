using System.Net.Mail;
using ShowingApi.Domain;

namespace ShowingApi.Common;

/// <summary>Small helpers shared by the handlers. Every failure becomes a 400 via DomainException.</summary>
public static class Validation
{
    public static string? NormaliseEmail(string? raw)
    {
        var e = raw?.Trim();
        if (string.IsNullOrEmpty(e) || e.Length > 254) return null;
        return MailAddress.TryCreate(e, out var addr) && addr.Address == e && e.Contains('@')
            ? e.ToLowerInvariant() : null;
    }

    public static T? ParseEnum<T>(string? raw, string field, List<string> errors) where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(raw)) { errors.Add($"{field} is required."); return null; }
        if (int.TryParse(raw, out _) || !Enum.TryParse<T>(raw.Trim(), ignoreCase: true, out var v))
        {
            errors.Add($"{field} must be one of: {string.Join(", ", Enum.GetNames<T>())}.");
            return null;
        }
        return v;
    }

    public static void ThrowIfAny(List<string> errors)
    {
        if (errors.Count > 0) throw new DomainException(ErrorKind.Validation, string.Join(" ", errors));
    }
}
