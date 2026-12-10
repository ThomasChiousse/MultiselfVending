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
