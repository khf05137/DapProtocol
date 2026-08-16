using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DapProtocol;

public class DapRequestEventArgs<TArguments> : EventArgs
{
    private readonly DapConnection _connection;
    private int _responded;

    protected DapConnection Connection => _connection;

    internal DapRequestEventArgs(
        DapConnection connection,
        int requestSequence,
        string command,
        TArguments arguments)
    {
        _connection = connection;
        RequestSequence = requestSequence;
        Command = command;
        Arguments = arguments;
    }

    public int RequestSequence { get; }

    public string Command { get; }

    public TArguments Arguments { get; }

    /// <summary>
    /// 既にresponseを送信したかを示します。
    /// launchのようにresponseを後から送る場合はfalseのままイベントハンドラを抜けても構いません。
    /// </summary>
    public bool HasResponded => Volatile.Read(ref _responded) != 0;

    public Task RespondAsync(
        object? body = null,
        CancellationToken cancellationToken = default)
    {
        MarkResponded();
        return _connection.SendResponseAsync(
            RequestSequence,
            Command,
            body,
            cancellationToken);
    }

    public Task RespondErrorAsync(
        string message,
        object? body = null,
        CancellationToken cancellationToken = default)
    {
        if (message is null)
        {
            throw new ArgumentNullException(nameof(message));
        }

        MarkResponded();
        return _connection.SendErrorResponseAsync(
            RequestSequence,
            Command,
            message,
            body,
            cancellationToken);
    }

    private void MarkResponded()
    {
        if (Interlocked.Exchange(ref _responded, 1) != 0)
        {
            throw new InvalidOperationException(
                $"DAP request '{Command}' (seq={RequestSequence}) には既にresponseが送信されています。");
        }
    }
}

public sealed class DapCustomRequestEventArgs : DapRequestEventArgs<JsonElement?>
{
    internal DapCustomRequestEventArgs(
        DapConnection connection,
        int requestSequence,
        string command,
        JsonElement? arguments)
        : base(connection, requestSequence, command, arguments)
    {
    }

    public T? DeserializeArguments<T>()
    {
        if (!Arguments.HasValue)
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(
            Arguments.Value.GetRawText(),
            Connection.SerializerOptions);
    }
}

public sealed class DapIncomingEventEventArgs : EventArgs
{
    internal DapIncomingEventEventArgs(
        int sequence,
        string eventName,
        JsonElement? body)
    {
        Sequence = sequence;
        EventName = eventName;
        Body = body;
    }

    public int Sequence { get; }

    public string EventName { get; }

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
