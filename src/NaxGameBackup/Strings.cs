using System.Globalization;

namespace NaxGameBackup;

public static class Strings
{
    public static bool IsGerman { get; private set; }

    public static void SetLanguage(string? setting)
    {
        if (string.Equals(setting, "de", StringComparison.OrdinalIgnoreCase))
            IsGerman = true;
        else if (string.Equals(setting, "en", StringComparison.OrdinalIgnoreCase))
            IsGerman = false;
        else
            IsGerman = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("de", StringComparison.OrdinalIgnoreCase);
    }

    public static string T(string en, string de) => IsGerman ? de : en;
}
