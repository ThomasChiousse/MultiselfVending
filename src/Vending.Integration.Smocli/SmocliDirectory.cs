using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Vending.Application.Accounts;
using Vending.Application.Configuration;

namespace Vending.Integration.Smocli;

/// <summary>
/// Customer accounts in the SMOCLI database: CLIENT (accounts created in the web app) and CREDIT (one balance
/// per customer and shop). Read directly in SQL; the shop id comes from the configuration or the API.
/// </summary>
public sealed class SmocliDirectory(SmocliOptions options, SmocliApi? api) : ICustomerDirectory, IDisposable
{
    private readonly SemaphoreSlim _storeGate = new(1, 1);
    private int? _storeId;

    /// <summary>IDEN_MAGASIN of this kiosk: configured, or asked once to the API.</summary>
    public async Task<int> StoreIdAsync(CancellationToken cancellationToken = default)
    {
        if (_storeId is { } known) return known;
        await _storeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_storeId is null)
            {
                if (int.TryParse(options.StoreId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var configured)) _storeId = configured;
                else if (api is not null) _storeId = await api.GetStoreIdAsync(cancellationToken).ConfigureAwait(false);
                else throw new InvalidOperationException("SMOCLI shop id unknown: set Kiosk:Accounts:Smocli:StoreId or the API settings.");
            }
            return _storeId.Value;
        }
        finally
        {
            _storeGate.Release();
        }
    }

    public async Task<RemoteCustomer?> FindByCardAsync(string cardNumber, CancellationToken cancellationToken = default)
    {
        var store = await StoreIdAsync(cancellationToken).ConfigureAwait(false);
        await using var cnx = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = """
            SELECT TOP 1 C.NUMERO_IDEN, C.NUMEROCARTE, C.CODECARTE, C.NOM, C.PRENOM, C.EMAIL, C.DATENAISSANCE, C.VERIFIER,
                   (SELECT TOP 1 MONTANT FROM CREDIT WHERE NUMERO_IDEN = C.NUMERO_IDEN AND IDEN_MAGASIN = @store) AS MONTANT
            FROM CLIENT C WHERE C.NUMEROCARTE = @card
            """;
        cmd.Parameters.Add(new SqlParameter("@card", SqlDbType.VarChar, 100) { Value = cardNumber });
        cmd.Parameters.Add(new SqlParameter("@store", SqlDbType.Int) { Value = store });
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) return null;

        return new RemoteCustomer(
            RemoteId: Convert.ToInt32(reader["NUMERO_IDEN"], CultureInfo.InvariantCulture),
            CardNumber: Text(reader["NUMEROCARTE"]) ?? cardNumber,
            PinCode: Text(reader["CODECARTE"]),
            FirstName: Text(reader["PRENOM"]),
            LastName: Text(reader["NOM"]),
            Email: Text(reader["EMAIL"]),
            BirthDate: reader["DATENAISSANCE"] is DateTime d ? DateOnly.FromDateTime(d)
                : DateTime.TryParse(Text(reader["DATENAISSANCE"]), CultureInfo.GetCultureInfo("fr-FR"), DateTimeStyles.None, out var parsed) ? DateOnly.FromDateTime(parsed) : null,
            Balance: reader["MONTANT"] is DBNull ? 0m : Convert.ToDecimal(reader["MONTANT"], CultureInfo.InvariantCulture),
            Verified: IsVerified(reader["VERIFIER"]));
    }

    public async Task SetBalanceAsync(int remoteId, decimal balance, CancellationToken cancellationToken = default)
    {
        var store = await StoreIdAsync(cancellationToken).ConfigureAwait(false);
        await using var cnx = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = """
            IF EXISTS (SELECT 1 FROM CREDIT WHERE NUMERO_IDEN = @customer AND IDEN_MAGASIN = @store)
                UPDATE CREDIT SET MONTANT = @amount WHERE NUMERO_IDEN = @customer AND IDEN_MAGASIN = @store
            ELSE
                INSERT INTO CREDIT (NUMERO_IDEN, IDEN_MAGASIN, MONTANT) VALUES (@customer, @store, @amount)
            """;
        cmd.Parameters.Add(new SqlParameter("@customer", SqlDbType.Int) { Value = remoteId });
        cmd.Parameters.Add(new SqlParameter("@store", SqlDbType.Int) { Value = store });
        cmd.Parameters.Add(new SqlParameter("@amount", SqlDbType.Decimal) { Precision = 10, Scale = 2, Value = balance });
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        var cnx = new SqlConnection(options.ConnectionString);
        try
        {
            await cnx.OpenAsync(ct).ConfigureAwait(false);
            return cnx;
        }
        catch
        {
            await cnx.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>VERIFIER as bit, number or text: 1 / true / O(ui) / Y(es) = verified; empty or anything else = not.</summary>
    internal static bool IsVerified(object value) => value switch
    {
        DBNull or null => false,
        bool b => b,
        byte or short or int or long or decimal => Convert.ToDecimal(value, CultureInfo.InvariantCulture) != 0,
        _ => Text(value)?.ToUpperInvariant() is "1" or "TRUE" or "O" or "OUI" or "Y" or "YES" or "V",
    };

    private static string? Text(object value) => value is DBNull or null ? null : Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim();

    public void Dispose() => _storeGate.Dispose();
}
