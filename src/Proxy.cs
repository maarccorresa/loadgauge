using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;

namespace Loadgauge
{
    /// <summary>
    /// Proxy HTTP que reparte las peticiones (round-robin) entre una lista de proxies
    /// que indica el usuario. No descarga ni descubre proxies: solo usa los que se le pasan.
    /// Acepta  host:puerto , http://host:puerto  y  http://usuario:clave@host:puerto .
    /// </summary>
    class RotatingProxy : IWebProxy
    {
        readonly Uri[] proxies;
        readonly ProxyCredentials creds = new ProxyCredentials();
        int idx = -1;

        public ICredentials Credentials { get { return creds; } set { } }

        public RotatingProxy(IEnumerable<string> entries)
        {
            var list = new List<Uri>();
            foreach (var entry in entries)
            {
                Uri clean; NetworkCredential cred;
                if (!TryParse(entry, out clean, out cred)) continue;
                list.Add(clean);
                if (cred != null) creds.Add(clean, cred);
            }
            proxies = list.ToArray();
        }

        public int Count { get { return proxies.Length; } }

        public Uri GetProxy(Uri destination)
        {
            if (proxies.Length == 0) return destination;
            int i = Interlocked.Increment(ref idx);
            return proxies[((i & 0x7fffffff) % proxies.Length)];
        }

        public bool IsBypassed(Uri host) { return proxies.Length == 0; }

        /// <summary>Normaliza una línea de proxy. Devuelve la Uri limpia (sin credenciales) y, aparte, sus credenciales.</summary>
        public static bool TryParse(string raw, out Uri clean, out NetworkCredential cred)
        {
            clean = null; cred = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.IndexOf("://", StringComparison.Ordinal) < 0) s = "http://" + s;
            Uri u;
            if (!Uri.TryCreate(s, UriKind.Absolute, out u)) return false;
            if (u.Scheme != "http" && u.Scheme != "https") return false;
            if (string.IsNullOrEmpty(u.Host)) return false;

            var b = new UriBuilder(u.Scheme, u.Host, u.Port < 0 ? (u.Scheme == "https" ? 443 : 8080) : u.Port);
            clean = b.Uri;
            if (!string.IsNullOrEmpty(u.UserInfo))
            {
                var parts = u.UserInfo.Split(new[] { ':' }, 2);
                cred = new NetworkCredential(Uri.UnescapeDataString(parts[0]),
                    parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "");
            }
            return true;
        }
    }

    /// <summary>Credenciales por proxy (host:puerto → usuario/clave), para proxies que piden autenticación.</summary>
    class ProxyCredentials : ICredentials
    {
        readonly Dictionary<string, NetworkCredential> map =
            new Dictionary<string, NetworkCredential>(StringComparer.OrdinalIgnoreCase);

        public void Add(Uri proxy, NetworkCredential cred) { map[Key(proxy)] = cred; }

        public NetworkCredential GetCredential(Uri uri, string authType)
        {
            NetworkCredential c;
            return map.TryGetValue(Key(uri), out c) ? c : null;
        }

        static string Key(Uri u) { return u.Host + ":" + u.Port; }
    }
}
