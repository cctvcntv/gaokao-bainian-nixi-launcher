using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace BainianLauncher
{
    /// <summary>极简本机 HTTP 服务（仅 127.0.0.1 随机端口），用于自测更新源与下载链路。</summary>
    public sealed class TinyHttpServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly Dictionary<string, byte[]> _routes;
        private readonly Thread _thread;
        private volatile bool _stop;
        public int Port { get; private set; }

        public TinyHttpServer(Dictionary<string, byte[]> routes)
        {
            _routes = routes;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "bn-tiny-http";
            _thread.Start();
        }

        private void Loop()
        {
            while (!_stop)
            {
                try
                {
                    TcpClient c = _listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate(object o) { Handle((TcpClient)o); }, c);
                }
                catch
                {
                    if (_stop) break;
                    Thread.Sleep(20);
                }
            }
        }

        private void Handle(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 15000;
                    NetworkStream ns = client.GetStream();
                    byte[] buf = new byte[4096];
                    int total = 0;
                    while (total < buf.Length)
                    {
                        int n = ns.Read(buf, total, buf.Length - total);
                        if (n <= 0) break;
                        total += n;
                        string s = Encoding.ASCII.GetString(buf, 0, total);
                        if (s.IndexOf("\r\n\r\n", StringComparison.Ordinal) >= 0) break;
                    }
                    string header = Encoding.ASCII.GetString(buf, 0, total);
                    string firstLine = header.Split('\n')[0].Trim();
                    string[] parts = firstLine.Split(' ');
                    string path = parts.Length > 1 ? parts[1] : "/";
                    int q = path.IndexOf('?');
                    if (q >= 0) path = path.Substring(0, q);
                    byte[] body;
                    if (_routes.TryGetValue(path, out body) && body != null)
                    {
                        string hdr = "HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n";
                        byte[] hb = Encoding.ASCII.GetBytes(hdr);
                        ns.Write(hb, 0, hb.Length);
                        int off = 0;
                        while (off < body.Length)
                        {
                            int chunk = Math.Min(65536, body.Length - off);
                            ns.Write(body, off, chunk);
                            off += chunk;
                        }
                        ns.Flush();
                    }
                    else
                    {
                        byte[] hb = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        ns.Write(hb, 0, hb.Length);
                    }
                }
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            _stop = true;
            try { _listener.Stop(); } catch { }
        }
    }
}
