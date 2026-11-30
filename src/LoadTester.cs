using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Loadgauge
{
    /// <summary>
    /// Motor de la prueba de carga (modelo cerrado): N usuarios virtuales, cada uno manda
    /// una petición tras otra sin solaparse consigo mismo, durante el tiempo indicado.
    /// </summary>
    class LoadTester
    {
        readonly Config cfg;
        readonly Metrics metrics = new Metrics();
        HttpClient client;
        int active;

        public Metrics Metrics { get { return metrics; } }
        public int ActiveUsers { get { return active; } }

        public LoadTester(Config cfg) { this.cfg = cfg; }

        public async Task RunAsync(CancellationToken external)
        {
            var uri = new Uri(cfg.Url.Trim());

            // Ajustes globales de .NET para poder mantener muchas conexiones a la vez.
            ServicePointManager.DefaultConnectionLimit = Math.Max(cfg.Users + 16, 64);
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.UseNagleAlgorithm = false;
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768; } catch { }
            var sp = ServicePointManager.FindServicePoint(uri);
            sp.ConnectionLimit = Math.Max(cfg.Users + 16, 64);

            RemoteCertificateValidationHook hook = null;
            var handler = new HttpClientHandler();
            handler.AllowAutoRedirect = cfg.FollowRedirects;
            handler.UseCookies = false;
            if (cfg.Proxies != null && cfg.Proxies.Count > 0)
            {
                var rp = new RotatingProxy(cfg.Proxies);
                if (rp.Count > 0) { handler.UseProxy = true; handler.Proxy = rp; }
                else handler.UseProxy = false;
            }
            else handler.UseProxy = false;
            handler.AutomaticDecompression = cfg.Decompress
                ? DecompressionMethods.GZip | DecompressionMethods.Deflate
                : DecompressionMethods.None;
            if (cfg.IgnoreCertErrors)
            {
                hook = new RemoteCertificateValidationHook();
                ServicePointManager.ServerCertificateValidationCallback = hook.Accept;
            }

            client = new HttpClient(handler, true);
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, cfg.TimeoutSec));
            client.DefaultRequestHeaders.ConnectionClose = !cfg.KeepAlive;
            if (!client.DefaultRequestHeaders.UserAgent.TryParseAdd("Loadgauge/1.0"))
                client.DefaultRequestHeaders.Add("User-Agent", "Loadgauge/1.0");

            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(external))
            {
                if (cfg.DurationSec > 0) cts.CancelAfter(TimeSpan.FromSeconds(cfg.DurationSec));
                var token = cts.Token;

                var workers = new Task[cfg.Users];
                int rampStepMs = cfg.RampSec > 0 && cfg.Users > 1 ? cfg.RampSec * 1000 / cfg.Users : 0;
                for (int i = 0; i < cfg.Users; i++)
                {
                    workers[i] = Worker(uri, token, cts);
                    if (rampStepMs > 0 && !token.IsCancellationRequested)
                    {
                        try { await Task.Delay(rampStepMs, token); }
                        catch (OperationCanceledException) { }
                    }
                }
                try { await Task.WhenAll(workers); }
                catch (OperationCanceledException) { }
            }

            if (hook != null) ServicePointManager.ServerCertificateValidationCallback = null;
            client.Dispose();
        }

        async Task Worker(Uri uri, CancellationToken ct, CancellationTokenSource cts)
        {
            Interlocked.Increment(ref active);
            var buffer = new byte[65536];
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    if (cfg.MaxRequests > 0 && metrics.Total >= cfg.MaxRequests) { cts.Cancel(); break; }
                    var sw = Stopwatch.StartNew();
                    try
                    {
                        using (var req = BuildRequest(uri))
                        using (var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                        {
                            long len = 0;
                            using (var s = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            {
                                int n;
                                while ((n = await s.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0) len += n;
                            }
                            sw.Stop();
                            metrics.RecordResponse((int)resp.StatusCode, sw.Elapsed.TotalMilliseconds, len);
                        }
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex)
                    {
                        sw.Stop();
                        metrics.RecordError(Classify(ex), sw.Elapsed.TotalMilliseconds);
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        }

        HttpRequestMessage BuildRequest(Uri uri)
        {
            var req = new HttpRequestMessage(new HttpMethod(cfg.Method.ToUpperInvariant()), uri);
            if (!string.IsNullOrEmpty(cfg.Body) &&
                (cfg.Method.Equals("POST", StringComparison.OrdinalIgnoreCase) ||
                 cfg.Method.Equals("PUT", StringComparison.OrdinalIgnoreCase) ||
                 cfg.Method.Equals("PATCH", StringComparison.OrdinalIgnoreCase)))
            {
                req.Content = new StringContent(cfg.Body, Encoding.UTF8);
                if (!string.IsNullOrWhiteSpace(cfg.ContentType))
                    req.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(cfg.ContentType);
            }
            foreach (var h in cfg.Headers)
            {
                if (req.Headers.TryAddWithoutValidation(h.Key, h.Value)) continue;
                if (req.Content != null) req.Content.Headers.TryAddWithoutValidation(h.Key, h.Value);
            }
            return req;
        }

        static string Classify(Exception ex)
        {
            while (ex is AggregateException && ex.InnerException != null) ex = ex.InnerException;
            if (ex is TaskCanceledException || ex is TimeoutException) return "Tiempo agotado";
            var we = ex as WebException;
            if (we != null) return "Red: " + we.Status;
            var se = ex.InnerException as System.Net.Sockets.SocketException ?? ex as System.Net.Sockets.SocketException;
            if (se != null) return "Socket: " + se.SocketErrorCode;
            if (ex is HttpRequestException) return "Conexión rechazada/cortada";
            return ex.GetType().Name;
        }
    }

    /// <summary>Acepta cualquier certificado (solo si el usuario activa esa opción para su propio servidor).</summary>
    class RemoteCertificateValidationHook
    {
        public bool Accept(object s, System.Security.Cryptography.X509Certificates.X509Certificate c,
            System.Security.Cryptography.X509Certificates.X509Chain ch, System.Net.Security.SslPolicyErrors e)
        {
            return true;
        }
    }
}
