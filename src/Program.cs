using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace Loadgauge
{
    static class Program
    {
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

        [STAThread]
        static int Main(string[] args)
        {
            ThreadPool.SetMinThreads(500, 500);
            if (args.Length > 0 && (args[0] == "--url" || args[0] == "--ayuda" || args[0] == "-h" || args[0] == "/?"))
            {
                try { AttachConsole(-1); } catch { }   // escribe en la consola que lanzó el programa
                return Console(args);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Abrir la ventana ya rellenada y arrancando:  --gui --url ... --usuarios ...
            if (args.Length > 0 && args[0] == "--gui")
            {
                string c1, r1;
                var cfg = Config.FromArgs(args, 1, out c1, out r1);
                Application.Run(new MainForm(cfg, true));
                return 0;
            }

            Application.Run(new MainForm());
            return 0;
        }

        // -------------------------------------------------------------- modo consola

        static int Console(string[] args)
        {
            if (args[0] != "--url") { PrintHelp(); return 0; }
            string csv, report;
            var cfg = Config.FromArgs(args, 0, out csv, out report);
            string err = cfg.Validate();
            if (err != null) { System.Console.Error.WriteLine(err); return 1; }

            if (cfg.Staged) return ConsoleStaged(cfg, csv, report);

            var tester = new LoadTester(cfg);
            var cts = new CancellationTokenSource();
            System.Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
            System.Console.WriteLine("Prueba: " + cfg.Method + " " + cfg.Url + " · " + cfg.Users + " usuarios · " +
                (cfg.DurationSec > 0 ? cfg.DurationSec + " s" : "Ctrl+C para parar"));

            var clock = Stopwatch.StartNew();
            long lastTotal = 0; double lastT = 0;
            var ticker = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    await Task.Delay(1000);
                    var s = tester.Metrics.Get();
                    double el = clock.Elapsed.TotalSeconds;
                    double rps = (s.Total - lastTotal) / Math.Max(el - lastT, 0.001);
                    lastTotal = s.Total; lastT = el;
                    System.Console.Write("\r{0,6:0.0}s  {1,9:N0} pet  {2,7:0} RPS  p50 {3,6:0}ms  p90 {4,6:0}ms  err {5,6:N0}   ",
                        el, s.Total, rps, s.P50, s.P90, s.Errors);
                }
            });

            tester.RunAsync(cts.Token).Wait();
            cts.Cancel();
            clock.Stop();
            var fin = tester.Metrics.Get();
            System.Console.WriteLine();
            System.Console.WriteLine();
            System.Console.WriteLine("Peticiones:   " + fin.Total.ToString("N0"));
            System.Console.WriteLine("RPS media:    " + (fin.Total / Math.Max(clock.Elapsed.TotalSeconds, 0.001)).ToString("N1"));
            System.Console.WriteLine("Errores:      " + fin.Errors.ToString("N0") + " (HTTP " + fin.HttpErrors + ", red " + fin.TransportErrors + ")");
            System.Console.WriteLine("Latencia ms:  media " + fin.Avg.ToString("0.0") + "  p50 " + fin.P50.ToString("0.0") +
                "  p90 " + fin.P90.ToString("0.0") + "  p99 " + fin.P99.ToString("0.0") + "  máx " + fin.Max.ToString("0.0"));
            System.Console.WriteLine("Códigos:      " + string.Join("  ", fin.Status.OrderBy(k => k.Key).Select(k => k.Key + ":" + k.Value)));

            if (report != null) File.WriteAllText(report, BuildReport(cfg, fin, clock.Elapsed.TotalSeconds), new UTF8Encoding(true));
            if (csv != null) File.WriteAllText(csv, BuildCsv(fin), new UTF8Encoding(true));
            return 0;
        }

        // -------------------------------------------------------------- modo escalones (consola)

        static int ConsoleStaged(Config cfg, string csv, string report)
        {
            var staged = new StagedTester(cfg);
            var cts = new CancellationTokenSource();
            System.Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
            System.Console.WriteLine("Prueba por escalones: " + cfg.Method + " " + cfg.Url);
            System.Console.WriteLine("Niveles: " + string.Join(", ", cfg.Stages) + " usuarios · " + cfg.StageSec + " s por nivel");
            System.Console.WriteLine("Rotura: errores > " + cfg.BreakErrorPct.ToString("0.#") + " %" +
                (cfg.BreakP90Ms > 0 ? " o p90 > " + cfg.BreakP90Ms.ToString("0") + " ms" : "") +
                (cfg.StopOnBreak ? " (para al romperse)" : "") + "\n");
            System.Console.WriteLine("  Usuarios      RPS     p50     p90     p99    Err%   Estado");
            System.Console.WriteLine("  --------  -------  ------  ------  ------  ------  ------");

            staged.StageCompleted = r =>
                System.Console.WriteLine("  {0,8}  {1,7:N0}  {2,5:0}ms  {3,5:0}ms  {4,5:0}ms  {5,5:0.0}%  {6}",
                    r.Users, r.Rps, r.P50, r.P90, r.P99, r.ErrorPct, r.Broken ? "ROTURA (" + r.BreakReason + ")" : "ok");

            staged.RunAsync(cts.Token).Wait();

            System.Console.WriteLine();
            var bp = staged.BreakPoint;
            var best = staged.BestThroughput;
            if (bp != null)
                System.Console.WriteLine("Punto de rotura: a partir de " + bp.Users + " usuarios (" + bp.BreakReason + ").");
            else
                System.Console.WriteLine("No se alcanzó el punto de rotura con los niveles probados.");
            if (best != null)
                System.Console.WriteLine("Mejor caudal útil: " + best.Rps.ToString("N0") + " RPS con " + best.Users +
                    " usuarios (p90 " + best.P90.ToString("0") + " ms, " + best.ErrorPct.ToString("0.0") + " % errores).");

            if (report != null) File.WriteAllText(report, BuildStagedReport(cfg, staged), new UTF8Encoding(true));
            if (csv != null) File.WriteAllText(csv, BuildStagedCsv(staged), new UTF8Encoding(true));
            return bp != null ? 2 : 0;   // 2 = se encontró rotura (útil para scripts)
        }

        static string BuildStagedReport(Config cfg, StagedTester staged)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== Informe de prueba por escalones ===");
            sb.AppendLine("Fecha:   " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
            sb.AppendLine("URL:     " + cfg.Method + " " + cfg.Url);
            sb.AppendLine("Niveles: " + string.Join(", ", cfg.Stages) + " usuarios · " + cfg.StageSec + " s por nivel");
            sb.AppendLine();
            sb.AppendLine("Usuarios;RPS;p50_ms;p90_ms;p99_ms;error_pct;estado");
            foreach (var r in staged.Results)
                sb.AppendLine(string.Join(";", new[] {
                    r.Users.ToString(), r.Rps.ToString("0.0", CultureInfo.InvariantCulture),
                    r.P50.ToString("0.0", CultureInfo.InvariantCulture), r.P90.ToString("0.0", CultureInfo.InvariantCulture),
                    r.P99.ToString("0.0", CultureInfo.InvariantCulture), r.ErrorPct.ToString("0.0", CultureInfo.InvariantCulture),
                    r.Broken ? "rotura" : "ok" }));
            sb.AppendLine();
            var bp = staged.BreakPoint;
            sb.AppendLine(bp != null
                ? "Punto de rotura: " + bp.Users + " usuarios (" + bp.BreakReason + ")."
                : "Sin rotura en los niveles probados.");
            var best = staged.BestThroughput;
            if (best != null) sb.AppendLine("Mejor caudal: " + best.Rps.ToString("N0") + " RPS con " + best.Users + " usuarios.");
            return sb.ToString();
        }

        static string BuildStagedCsv(StagedTester staged)
        {
            var sb = new StringBuilder();
            sb.AppendLine("usuarios;segundos;peticiones;correctas;errores_http;errores_red;rps;p50_ms;p90_ms;p95_ms;p99_ms;error_pct;rotura");
            foreach (var r in staged.Results)
                sb.AppendLine(string.Join(";", new[] {
                    r.Users.ToString(), r.Seconds.ToString("0.0", CultureInfo.InvariantCulture),
                    r.Total.ToString(), r.Ok.ToString(), r.HttpErrors.ToString(), r.TransportErrors.ToString(),
                    r.Rps.ToString("0.0", CultureInfo.InvariantCulture), r.P50.ToString("0.0", CultureInfo.InvariantCulture),
                    r.P90.ToString("0.0", CultureInfo.InvariantCulture), r.P95.ToString("0.0", CultureInfo.InvariantCulture),
                    r.P99.ToString("0.0", CultureInfo.InvariantCulture), r.ErrorPct.ToString("0.0", CultureInfo.InvariantCulture),
                    r.Broken ? "1" : "0" }));
            return sb.ToString();
        }

        static string BuildReport(Config cfg, Snapshot s, double elapsed)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== Informe de prueba de carga ===");
            sb.AppendLine("Fecha:        " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
            sb.AppendLine("URL:          " + cfg.Url);
            sb.AppendLine("Método:       " + cfg.Method + "   Usuarios: " + cfg.Users + "   Duración: " + elapsed.ToString("0.0") + " s");
            sb.AppendLine("Peticiones:   " + s.Total.ToString("N0") + "   RPS media: " + (s.Total / Math.Max(elapsed, 0.001)).ToString("N1"));
            sb.AppendLine("Errores:      HTTP " + s.HttpErrors + ", red " + s.TransportErrors);
            sb.AppendLine("Latencia ms:  media " + s.Avg.ToString("0.0") + "  p50 " + s.P50.ToString("0.0") +
                "  p90 " + s.P90.ToString("0.0") + "  p95 " + s.P95.ToString("0.0") + "  p99 " + s.P99.ToString("0.0") + "  máx " + s.Max.ToString("0.0"));
            sb.AppendLine("Códigos:");
            foreach (var kv in s.Status.OrderBy(k => k.Key)) sb.AppendLine("  " + kv.Key + ": " + kv.Value.ToString("N0"));
            foreach (var kv in s.ErrorKinds.OrderByDescending(k => k.Value)) sb.AppendLine("  " + kv.Key + ": " + kv.Value.ToString("N0"));
            return sb.ToString();
        }

        static string BuildCsv(Snapshot s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("metrica;valor");
            sb.AppendLine("peticiones;" + s.Total);
            sb.AppendLine("correctas;" + s.Ok);
            sb.AppendLine("errores_http;" + s.HttpErrors);
            sb.AppendLine("errores_red;" + s.TransportErrors);
            sb.AppendLine("p50_ms;" + s.P50.ToString("0.0", CultureInfo.InvariantCulture));
            sb.AppendLine("p90_ms;" + s.P90.ToString("0.0", CultureInfo.InvariantCulture));
            sb.AppendLine("p99_ms;" + s.P99.ToString("0.0", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        static void PrintHelp()
        {
            System.Console.WriteLine("Loadgauge.exe (sin argumentos abre la ventana)\n");
            System.Console.WriteLine("Modo consola:");
            System.Console.WriteLine("  Loadgauge.exe --url https://tu-sitio/ --usuarios 50 --duracion 30 [--rampa 5]");
            System.Console.WriteLine("       [--metodo GET] [--timeout 20] [--cuerpo \"...\"] [--sin-cert] [--redireccion]");
            System.Console.WriteLine("       [--proxy http://host:puerto] [--csv salida.csv] [--informe salida.txt]");
            System.Console.WriteLine("  (--proxy se puede repetir; se reparten por turnos. Solo proxies tuyos o autorizados.)");
            System.Console.WriteLine("\nEscalones de carga (sube usuarios por niveles y busca el punto de rotura):");
            System.Console.WriteLine("  Loadgauge.exe --url https://tu-sitio/ --escalones \"10,25,50,100,200\" --escalon-seg 15");
            System.Console.WriteLine("       [--rotura-errores 2] [--rotura-p90 800] [--sin-parar] [--csv niveles.csv]");
            System.Console.WriteLine("  (--escalones admite listas \"10,25,50\" y rangos \"10-200/5\". Code de salida 2 = hubo rotura.)");
            System.Console.WriteLine("\nÚsalo solo contra servidores tuyos o con permiso por escrito del dueño.");
        }
    }
}
