using System;
using System.Collections.Generic;
using System.Net;

namespace Loadgauge
{
    /// <summary>Parámetros de una prueba de carga.</summary>
    class Config
    {
        public string Url = "";
        public string Method = "GET";
        public int Users = 50;          // usuarios virtuales (peticiones simultáneas en vuelo)
        public int DurationSec = 30;    // 0 = hasta pulsar Detener
        public int RampSec = 5;         // arranque progresivo de los usuarios
        public int TimeoutSec = 20;
        public long MaxRequests = 0;    // 0 = sin límite
        public bool FollowRedirects = false;
        public bool Decompress = true;
        public bool IgnoreCertErrors = false;
        public bool KeepAlive = true;
        public string Body = "";
        public string ContentType = "application/json";
        public List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();
        public List<string> Proxies = new List<string>();   // proxies propios del usuario (round-robin); vacío = conexión directa

        /// <summary>Lee la configuración de los argumentos de línea de comandos. Devuelve csv/informe por referencia.</summary>
        public static Config FromArgs(string[] args, int start, out string csv, out string report)
        {
            var c = new Config();
            csv = null; report = null;
            for (int i = start; i + 1 < args.Length; i += 2)
            {
                string val = args[i + 1];
                switch (args[i])
                {
                    case "--url": c.Url = val; break;
                    case "--usuarios": c.Users = int.Parse(val); break;
                    case "--duracion": c.DurationSec = int.Parse(val); break;
                    case "--rampa": c.RampSec = int.Parse(val); break;
                    case "--metodo": c.Method = val; break;
                    case "--timeout": c.TimeoutSec = int.Parse(val); break;
                    case "--cuerpo": c.Body = val; break;
                    case "--content-type": c.ContentType = val; break;
                    case "--cabecera":
                        int p = val.IndexOf(':');
                        if (p > 0) c.Headers.Add(new KeyValuePair<string, string>(val.Substring(0, p).Trim(), val.Substring(p + 1).Trim()));
                        break;
                    case "--csv": csv = val; break;
                    case "--informe": report = val; break;
                    case "--proxy": c.Proxies.Add(val); break;
                    case "--sin-cert": c.IgnoreCertErrors = val != "0"; i--; break;
                    case "--redireccion": c.FollowRedirects = val != "0"; i--; break;
                }
            }
            return c;
        }

        public string Validate()
        {
            Uri u;
            if (string.IsNullOrWhiteSpace(Url)) return "Falta la URL.";
            if (!Uri.TryCreate(Url.Trim(), UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https"))
                return "La URL no es válida (debe empezar por http:// o https://).";
            if (Users < 1) return "Debe haber al menos 1 usuario.";
            if (DurationSec < 0) return "La duración no puede ser negativa.";
            foreach (var p in Proxies)
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                Uri dummy; NetworkCredential dc;
                if (!RotatingProxy.TryParse(p, out dummy, out dc))
                    return "Proxy no válido: \"" + p.Trim() + "\" (usa host:puerto o http://host:puerto).";
            }
            return null;
        }
    }
}
