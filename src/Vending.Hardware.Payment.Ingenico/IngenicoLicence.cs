namespace Vending.Hardware.Payment.Ingenico;

/// <summary>
/// CB.dll's licence: "bleutec.txt" next to the exe, made by hand from the TPE's serial number (one per kiosk).
/// Without a matching file the DLL refuses the terminal and silently ignores every request.
/// </summary>
public static class IngenicoLicence
{
    public const string FileName = "bleutec.txt";

    /// <summary>Null when the file is there, otherwise what is wrong (French, shown to the operator).</summary>
    public static string? Problem(string exeFolder)
    {
        var path = Path.Combine(exeFolder, FileName);
        if (!File.Exists(path)) return $"Le fichier de licence Ingenico « {FileName} » est absent du dossier {exeFolder}.";
        if (string.IsNullOrWhiteSpace(File.ReadAllText(path))) return $"Le fichier de licence Ingenico « {path} » est vide.";
        return null;
    }
}

/// <summary>
/// CB.dll finds the TPE's frames (STX "A" ... DLE ETX) with culture-sensitive <c>IndexOf</c>. Under ICU (the .NET
/// default) control characters are ignored, so the DLL never recognises an answer: it does not acknowledge it, the
/// TPE gives up after 3 s with EOT, and fin_initialisation never comes. Windows NLS (UseNls in the kiosk's
/// runtimeconfig.json) searches them like .NET Framework did.
/// </summary>
public static class IngenicoTextSearch
{
    /// <summary>Null when the DLL can read frames in this process; otherwise what is wrong.</summary>
    public static string? Problem()
    {
        const string frame = "\u0002Aj12\u0010\u0003x";
        var start = frame.IndexOf("\u0002A", StringComparison.CurrentCulture);
        var end = start < 0 ? -1 : frame.IndexOf("\u0010\u0003", start, StringComparison.CurrentCulture);
        if (start == 0 && end == 5) return null;
        return "Le kiosque ne tourne pas en mode de comparaison NLS (Vending.Kiosk.runtimeconfig.json doit contenir " +
            "\"System.Globalization.UseNls\": true) : la DLL Ingenico ne reconnaîtra aucune réponse du TPE " +
            $"(test : début {start}, fin {end}, attendu 0 et 5).";
    }
}
