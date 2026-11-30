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
            System.Console.WriteLine("\nÚsalo solo contra servidores tuyos o con permiso por escrito del dueño.");
        }
    }
}
