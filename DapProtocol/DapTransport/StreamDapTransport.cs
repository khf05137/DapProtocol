using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DapProtocol;

/// <summary>
/// Streamを使用するDAP transportです。
/// 標準入出力、NetworkStreamのどちらにも使用できます。
/// </summary>
public sealed class StreamDapTransport : IDapTransport
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly bool _leaveOpen;
    private bool _disposed;

    public StreamDapTransport(
        Stream input,
        Stream output,
        bool leaveOpen = false)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _leaveOpen = leaveOpen;
    }

    public Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        return _input.ReadAsync(buffer, offset, count, cancellationToken);
    }

    public Task WriteAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        return _output.WriteAsync(buffer, offset, count, cancellationToken);
    }

    public Task FlushAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        return _output.FlushAsync(cancellationToken);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_leaveOpen)
        {
            return;
        }

        if (ReferenceEquals(_input, _output))
        {
            _input.Dispose();
            return;
        }

        _input.Dispose();
        _output.Dispose();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(StreamDapTransport));
        }
    }
}
