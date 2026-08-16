using System;
using System.Threading;
using System.Threading.Tasks;

namespace DapProtocol;

/// <summary>
/// DAPの物理的な送受信経路を抽象化します。
/// DAP framingやJSONの知識は持ちません。
/// </summary>
public interface IDapTransport : IDisposable
{
    Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken);

    Task WriteAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken);

    Task FlushAsync(CancellationToken cancellationToken);
}
