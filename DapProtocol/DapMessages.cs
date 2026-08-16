using System;
using System.Text.Json;

namespace DapProtocol;

public sealed class DapResponseMessage
{
    internal DapResponseMessage(
        int sequence,
        int requestSequence,
        bool success,
        string command,
        string? message,
        JsonElement? body)
    {
        Sequence = sequence;
        RequestSequence = requestSequence;
        Success = success;
        Command = command;
        Message = message;
        Body = body;
    }

    public int Sequence { get; }

    public int RequestSequence { get; }

    public bool Success { get; }

    public string Command { get; }

    public string? Message { get; }

    public JsonElement? Body { get; }

    public T? DeserializeBody<T>()
    {
        if (!Body.HasValue)
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(
            Body.Value.GetRawText(),
            DapConnection.DefaultSerializerOptions);
    }
}
