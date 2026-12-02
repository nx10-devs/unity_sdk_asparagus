using System;
using System.Diagnostics;
using System.IO;
using System.Net;

namespace NX10.Internal.Network
{
    /// <summary>
    /// Synchronous off-main-thread HTTP batch upload transport used exclusively by <c>NX10Worker</c>
    /// during lifecycle transitions (<c>OnApplicationPause(true)</c>, <c>StopSession()</c>, and <c>OnApplicationQuit()</c>)
    /// when Unity's main-thread <c>Update()</c> loop or <c>UnityWebRequest</c> pump is paused or tearing down.
    /// </summary>
    public interface IBatchFlushTransport
    {
        HttpResponseResult SendPostBlocking(in HttpRequestSpec spec, int timeoutMs);
    }

    /// <summary>
    /// Zero-dependency BCL <see cref="HttpWebRequest"/> implementation of <see cref="IBatchFlushTransport"/>.
    /// Strictly fault-contained: never throws, enforces bounded connect/read/write timeouts, disables HTTP
    /// keep-alive for clean socket teardown, and omits <c>Content-Encoding</c> when uncompressed.
    /// </summary>
    public sealed class HttpWebRequestBatchFlushTransport : IBatchFlushTransport
    {
        private const int MinTimeoutMs = 100;
        private const int MaxTimeoutMs = 15000;
        private const int MaxResponseBodyBytes = 65536;

        public HttpResponseResult SendPostBlocking(in HttpRequestSpec spec, int timeoutMs)
        {
            if (string.IsNullOrEmpty(spec.Url) || timeoutMs <= 0)
            {
                return new HttpResponseResult(0L, null, 0, 0u, "Invalid flush request URL or timeout.");
            }

            int clampedTimeoutMs = timeoutMs < MinTimeoutMs
                ? MinTimeoutMs
                : (timeoutMs > MaxTimeoutMs ? MaxTimeoutMs : timeoutMs);

            long startTicks = Stopwatch.GetTimestamp();
            try
            {
#pragma warning disable SYSLIB0014
                HttpWebRequest req = WebRequest.CreateHttp(spec.Url);
#pragma warning restore SYSLIB0014

                string method = string.IsNullOrEmpty(spec.Method) ? "POST" : spec.Method;
                req.Method = method;
                req.Timeout = clampedTimeoutMs;
                req.ReadWriteTimeout = clampedTimeoutMs;
                req.KeepAlive = false;
                req.AllowAutoRedirect = true;
                if (req.RequestUri != null && req.RequestUri.IsLoopback)
                {
                    req.Proxy = null;
                }
                try { req.ServicePoint.Expect100Continue = false; } catch { }

                if (!string.IsNullOrEmpty(spec.ContentType))
                {
                    req.ContentType = spec.ContentType;
                }

                if (!string.IsNullOrEmpty(spec.BearerToken))
                {
                    req.Headers["Authorization"] = "Bearer " + spec.BearerToken;
                }

                // Per session.proto line 114: set Content-Encoding: gzip ONLY when compressed; omit otherwise.
                if (string.Equals(spec.ContentEncoding, "gzip", StringComparison.OrdinalIgnoreCase))
                {
                    req.Headers["Content-Encoding"] = "gzip";
                }

                bool isGetOrHead = string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase);

                if (!isGetOrHead)
                {
                    int bodyLen = (spec.Body != null && spec.BodyLength > 0)
                        ? Math.Min(spec.BodyLength, spec.Body.Length)
                        : 0;
                    req.ContentLength = bodyLen;

                    if (bodyLen > 0)
                    {
                        using (Stream reqStream = req.GetRequestStream())
                        {
                            reqStream.Write(spec.Body, 0, bodyLen);
                            reqStream.Flush();
                        }
                    }
                }

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    long statusCode = (long)resp.StatusCode;
                    byte[] respBody = ReadBoundedResponseBytes(resp, out int respBodyLen);
                    uint rttMs = ComputeElapsedMs(startTicks);
                    return new HttpResponseResult(statusCode, respBody, respBodyLen, rttMs, null);
                }
            }
            catch (WebException wex)
            {
                uint rttMs = ComputeElapsedMs(startTicks);
                if (wex.Response is HttpWebResponse errResp)
                {
                    try
                    {
                        long statusCode = (long)errResp.StatusCode;
                        byte[] errBody = ReadBoundedResponseBytes(errResp, out int errBodyLen);
                        return new HttpResponseResult(statusCode, errBody, errBodyLen, rttMs, wex.Message);
                    }
                    catch
                    {
                        return new HttpResponseResult(0L, null, 0, rttMs, wex.Message);
                    }
                    finally
                    {
                        try { errResp.Dispose(); } catch { }
                    }
                }

                return new HttpResponseResult(0L, null, 0, rttMs, wex.Message);
            }
            catch (Exception ex)
            {
                uint rttMs = ComputeElapsedMs(startTicks);
                return new HttpResponseResult(0L, null, 0, rttMs, ex.Message);
            }
        }

        private static byte[] ReadBoundedResponseBytes(HttpWebResponse response, out int bytesReadTotal)
        {
            bytesReadTotal = 0;
            if (response == null)
            {
                return null;
            }

            try
            {
                using (Stream stream = response.GetResponseStream())
                {
                    if (stream == null)
                    {
                        return null;
                    }

                    using (MemoryStream ms = new MemoryStream(256))
                    {
                        byte[] scratch = new byte[1024];
                        int remaining = MaxResponseBodyBytes;
                        while (remaining > 0)
                        {
                            int toRead = remaining < scratch.Length ? remaining : scratch.Length;
                            int read = stream.Read(scratch, 0, toRead);
                            if (read <= 0)
                            {
                                break;
                            }

                            ms.Write(scratch, 0, read);
                            remaining -= read;
                        }

                        bytesReadTotal = (int)ms.Length;
                        return bytesReadTotal > 0 ? ms.ToArray() : Array.Empty<byte>();
                    }
                }
            }
            catch
            {
                bytesReadTotal = 0;
                return null;
            }
        }

        private static uint ComputeElapsedMs(long startTicks)
        {
            long delta = Stopwatch.GetTimestamp() - startTicks;
            if (delta <= 0L || Stopwatch.Frequency <= 0L)
            {
                return 0u;
            }

            long ms = (delta * 1000L) / Stopwatch.Frequency;
            if (ms < 0L) return 0u;
            if (ms > uint.MaxValue) return uint.MaxValue;
            return (uint)ms;
        }
    }
}
