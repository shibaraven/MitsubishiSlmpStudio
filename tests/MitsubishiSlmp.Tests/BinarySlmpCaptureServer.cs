using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace MitsubishiSlmp.Tests;

internal sealed class BinarySlmpCaptureServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Task<byte[]> _requestTask;

    public BinarySlmpCaptureServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _requestTask = Task.Run(CaptureOnce);
    }

    public int Port { get; }

    public byte[] WaitForRequest()
    {
        if (!_requestTask.Wait(TimeSpan.FromSeconds(3)))
            throw new TimeoutException("Timed out waiting for SLMP request.");

        return _requestTask.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _listener.Stop();
    }

    private byte[] CaptureOnce()
    {
        using Socket socket = _listener.AcceptSocket();
        byte[] header = ReceiveExact(socket, 9);
        int bodyLength = header[7] | (header[8] << 8);
        byte[] body = ReceiveExact(socket, bodyLength);

        byte[] request = new byte[header.Length + body.Length];
        Buffer.BlockCopy(header, 0, request, 0, header.Length);
        Buffer.BlockCopy(body, 0, request, header.Length, body.Length);

        socket.Send(new byte[]
        {
            0xD0, 0x00, 0x00, 0xFF, 0xFF, 0x03, 0x00, 0x02, 0x00,
            0x00, 0x00
        });

        return request;
    }

    private static byte[] ReceiveExact(Socket socket, int count)
    {
        byte[] buffer = new byte[count];
        int received = 0;
        while (received < count)
        {
            int n = socket.Receive(buffer, received, count - received, SocketFlags.None);
            if (n <= 0) throw new SocketException();
            received += n;
        }
        return buffer;
    }
}
