using System;
using System.Collections.Generic;
using System.Globalization;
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

        // --- Escalones de carga: sube los usuarios por niveles para hallar el punto de rotura ---
        public bool Staged = false;
        public List<int> Stages = new List<int>();   // niveles de usuarios, p. ej. 10, 25, 50, 100
        public int StageSec = 15;                     // segundos que dura cada nivel
        public double BreakErrorPct = 2.0;            // % de errores que marca la rotura (0 = no mirar errores)
        public double BreakP90Ms = 0;                 // p90 (ms) que marca la rotura (0 = no mirar latencia)
        public bool StopOnBreak = true;               // parar en cuanto se detecta la rotura

        /// <summary>Copia la configuración (para derivar cada nivel de los escalones).</summary>
        public Config Clone()
        {
            var c = (Config)MemberwiseClone();
            c.Headers = new List<KeyValuePair<string, string>>(Headers);
            c.Proxies = new List<string>(Proxies);
            c.Stages = new List<int>(Stages);
            return c;
        }

        /// <summary>Convierte "10, 25, 50-200/4" en una lista de niveles. Admite listas y rangos inicio-fin/pasos.</summary>
        public static List<int> ParseStages(string text)
        {
            var list = new List<int>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (var part in text.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var token = part.Trim();
                if (token.Length == 0) continue;
                int slash = token.IndexOf('/');
                int steps = 0;
                string range = token;
                if (slash > 0) { int.TryParse(token.Substring(slash + 1).Trim(), out steps); range = token.Substring(0, slash); }
                int dash = range.IndexOf('-', 1);
                if (dash > 0 && steps >= 2)
                {
                    int a, b;
                    if (int.TryParse(range.Substring(0, dash).Trim(), out a) && int.TryParse(range.Substring(dash + 1).Trim(), out b))
                        for (int k = 0; k < steps; k++)
                            list.Add((int)Math.Round(a + (b - a) * (double)k / (steps - 1)));
                }
                else
                {
                    int v;
                    if (int.TryParse(range.Trim(), out v) && v >= 1) list.Add(v);
                }
            }
            return list;
        }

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
                    case "--escalones": c.Staged = true; c.Stages = ParseStages(val); break;
                    case "--escalon-seg": c.StageSec = int.Parse(val); break;
                    case "--rotura-errores": c.BreakErrorPct = double.Parse(val, CultureInfo.InvariantCulture); break;
                    case "--rotura-p90": c.BreakP90Ms = double.Parse(val, CultureInfo.InvariantCulture); break;
                    case "--sin-parar": c.StopOnBreak = val == "0"; i--; break;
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
            if (Staged)
            {
                if (Stages == null || Stages.Count == 0) return "Indica al menos un nivel de usuarios para los escalones (p. ej. 10, 25, 50).";
                foreach (var lvl in Stages) if (lvl < 1) return "Cada nivel de escalones debe tener al menos 1 usuario.";
                if (StageSec < 1) return "Cada nivel debe durar al menos 1 segundo.";
            }
            else
            {
                if (Users < 1) return "Debe haber al menos 1 usuario.";
                if (DurationSec < 0) return "La duración no puede ser negativa.";
            }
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
