namespace Vending.Persistence.Entities;

/// <summary>
/// Where the backoffice puts pictures and videos (single row, Id = 1), written by the backoffice and read by
/// the kiosk. Stored in clear text on purpose: both sides need it and the database is the shop's own.
/// </summary>
public sealed class MediaServerEntity
{
    public int Id { get; set; } = 1;
    public bool IsEnabled { get; set; } = true;
    public string Host { get; set; } = "";
    public int Port { get; set; } = 21;
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>Explicit FTPS (AUTH TLS). Off = plain FTP.</summary>
    public bool UseTls { get; set; }
    /// <summary>Remote folder holding the catalogue pictures (file names as in the catalogue's image fields).</summary>
    public string ImageFolder { get; set; } = "/images";
    public string VideoFolder { get; set; } = "/videos";
}

/// <summary>
/// A home-screen video. Ids come from the backoffice. <see cref="ShowFrom"/> / <see cref="ShowUntil"/> are a
/// yearly period as MMdd (1201 → 1231 for Christmas; 1215 → 0106 crosses the new year); both null = all year.
/// </summary>
public sealed class HomeVideoEntity
{
    public int Id { get; set; }
    public string FileName { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public int SortOrder { get; set; }
    public int? ShowFrom { get; set; }
    public int? ShowUntil { get; set; }
}
