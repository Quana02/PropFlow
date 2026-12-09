using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace PropFlow.IntegrationTests;

// Loopback capture only: accepts SMTP into memory and never relays to another server.
internal sealed class ApartmentNoticeSmtpSink : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource lifetime = new();
    private readonly ConcurrentBag<Task> connections = [];
    private readonly Task accept;
    private bool disposed;
    public ConcurrentQueue<string> Messages { get; } = new();
    public ConcurrentQueue<string> Recipients { get; } = new();
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public ApartmentNoticeSmtpSink() { listener.Start(); accept = Accept(); }
    private async Task Accept()
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
                connections.Add(Handle(await listener.AcceptTcpClientAsync(lifetime.Token)));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (SocketException) when (lifetime.IsCancellationRequested) { }
    }
    private async Task Handle(TcpClient client)
    {
        using (client)
        {
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            try
            {
                await writer.WriteLineAsync("220 localhost PropFlow test capture");
                while (await reader.ReadLineAsync(lifetime.Token) is { } line)
                {
                    if (line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase))
                    {
                        await writer.WriteLineAsync("354 End with a dot");
                        var body = new StringBuilder();
                        while (await reader.ReadLineAsync(lifetime.Token) is { } part && part != ".") body.AppendLine(part);
                        Messages.Enqueue(body.ToString());
                        await writer.WriteLineAsync("250 Captured locally");
                    }
                    else if (line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
                    { Recipients.Enqueue(line); await writer.WriteLineAsync("250 Recipient captured"); }
                    else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                    { await writer.WriteLineAsync("221 Closing"); return; }
                    else await writer.WriteLineAsync("250 localhost");
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (IOException) { }
        }
    }
    public static string Body(string raw)
    {
        var parts=raw.Replace("\r\n","\n").Split("\n\n",2);
        if(parts.Length!=2) throw new FormatException("Missing MIME body.");
        if(Regex.IsMatch(parts[0],@"Content-Transfer-Encoding:\s*base64",RegexOptions.IgnoreCase))
            return Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
        if(Regex.IsMatch(parts[0],@"Content-Transfer-Encoding:\s*quoted-printable",RegexOptions.IgnoreCase))
        {
            var body=parts[1].Replace("=\n","");
            using var bytes=new MemoryStream();
            for(var i=0;i<body.Length;i++)
                if(body[i]=='=' && i+2<body.Length && byte.TryParse(body.AsSpan(i+1,2),System.Globalization.NumberStyles.HexNumber,null,out var value))
                { bytes.WriteByte(value);i+=2; }
                else foreach(var valueByte in Encoding.UTF8.GetBytes(body[i].ToString())) bytes.WriteByte(valueByte);
            return Encoding.UTF8.GetString(bytes.ToArray());
        }
        return parts[1];
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel(); listener.Stop();
        await accept; await Task.WhenAll(connections);
        lifetime.Dispose();
    }
}
