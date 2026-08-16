using System;
using System.Threading.Tasks;

namespace DapProtocol;

/// <summary>
/// DAP request受信用の非同期イベントデリゲートです。
/// async voidを避けるためTaskを返します。
/// </summary>
public delegate Task DapRequestReceivedEventHandler<TArguments>(
    object sender,
    DapRequestEventArgs<TArguments> e);

public delegate Task DapCustomRequestReceivedEventHandler(
    object sender,
    DapCustomRequestEventArgs e);

public delegate Task DapEventReceivedEventHandler(
    object sender,
    DapIncomingEventEventArgs e);

public sealed class DapHandlerExceptionEventArgs : EventArgs
{
    public DapHandlerExceptionEventArgs(string messageName, Exception exception)
    {
        MessageName = messageName;
        Exception = exception;
    }

    public string MessageName { get; }

    public Exception Exception { get; }
}
