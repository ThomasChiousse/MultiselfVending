using System.Text.Json.Serialization;

namespace Vending.Hardware.Payment.Pax;

/// <summary>Request line sent to the bridge (one JSON object per line).</summary>
internal sealed record MpaRequest
{
    [JsonPropertyName("version")] public int Version { get; init; } = 1;
    [JsonPropertyName("requestId")] public required string RequestId { get; init; }
    [JsonPropertyName("command")] public required string Command { get; init; }
    [JsonPropertyName("token")] public required string Token { get; init; }

    /// <summary>In cents.</summary>
    [JsonPropertyName("amount")] public long? Amount { get; init; }
    [JsonPropertyName("currency")] public string? Currency { get; init; }
    [JsonPropertyName("transactionUniqueId")] public string? TransactionUniqueId { get; init; }
    [JsonPropertyName("instanceName")] public string? InstanceName { get; init; }
}

internal sealed record MpaReply
{
    [JsonPropertyName("version")] public int Version { get; init; }
    [JsonPropertyName("requestId")] public string? RequestId { get; init; }

    /// <summary>PONG, QUEUED, APPROVED, DECLINED, CANCELLED, AN_ERROR_OCCURED, INVALID_REQUEST, TRANSACTION_TYPE_NOT_SUPPORTED, INITIAL_AUTHORIZATION_NOT_FOUND...</summary>
    [JsonPropertyName("status")] public string? Status { get; init; }
    [JsonPropertyName("mpaResponse")] public MpaResponse? MpaResponse { get; init; }
}

internal sealed record MpaResponse
{
    [JsonPropertyName("responseType")] public string? ResponseType { get; init; }
    [JsonPropertyName("responseResult")] public string? ResponseResult { get; init; }
    [JsonPropertyName("responseInfo")] public string? ResponseInfo { get; init; }
    [JsonPropertyName("transactionUniqueId")] public string? TransactionUniqueId { get; init; }

    /// <summary>INITIALIZATION for a pre-auth, COMPLETION for a register.</summary>
    [JsonPropertyName("transactionSubType")] public string? TransactionSubType { get; init; }
    [JsonPropertyName("transactionAmount")] public string? TransactionAmount { get; init; }
    [JsonPropertyName("transactionDate")] public string? TransactionDate { get; init; }
    [JsonPropertyName("transactionTime")] public string? TransactionTime { get; init; }
    [JsonPropertyName("cardholderReceipt")] public string? CardholderReceipt { get; init; }
    [JsonPropertyName("merchantReceipt")] public string? MerchantReceipt { get; init; }
    [JsonPropertyName("instanceName")] public string? InstanceName { get; init; }
}
