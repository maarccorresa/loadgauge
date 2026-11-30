using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Loadgauge
{
    /// <summary>Resultado de un nivel de carga (un "escalón").</summary>
    class StageResult
    {
        public int Index;
        public int Users;
        public double Seconds;
        public long Total, Ok, HttpErrors, TransportErrors, Bytes;
        public double Rps, Avg, P50, P90, P95, P99, Max;
        public bool Broken;         // este nivel cruzó el umbral de rotura
        public string BreakReason;  // por qué se considera roto (errores o latencia)

        public long Errors { get { return HttpErrors + TransportErrors; } }
        public double ErrorPct { get { return Total > 0 ? 100.0 * Errors / Total : 0; } }
    }

    /// <summary>
    /// Ejecuta una prueba por niveles: lanza cada nivel de usuarios durante StageSec segundos,
    /// mide su rendimiento por separado y detecta el punto de rotura (cuando se disparan los
    /// errores o la latencia). Reutiliza el motor LoadTester, uno por nivel.
    /// </summary>
    class StagedTester
    {
        readonly Config baseCfg;
        readonly List<StageResult> results = new List<StageResult>();

        public StagedTester(Config cfg) { baseCfg = cfg; }

        /// <summary>Tester del nivel que se está ejecutando ahora (para la vista en vivo).</summary>
        public LoadTester Current { get; private set; }
        public int CurrentUsers { get; private set; }
        public int StageIndex { get; private set; }
        public IReadOnlyList<StageResult> Results { get { return results; } }

        public Action<int, int> StageStarted;     // (índice, usuarios)
        public Action<StageResult> StageCompleted;

        /// <summary>Primer nivel marcado como roto, o null si ninguno lo estuvo.</summary>
        public StageResult BreakPoint { get { return results.FirstOrDefault(r => r.Broken); } }
        /// <summary>Nivel con más RPS sostenido sin romperse (mejor caudal útil).</summary>
        public StageResult BestThroughput
        {
            get
            {
                StageResult best = null;
                foreach (var r in results)
                {
                    if (r.Broken) continue;
                    if (best == null || r.Rps > best.Rps) best = r;
                }
                return best ?? results.LastOrDefault();
            }
        }

        public async Task RunAsync(CancellationToken ct)
        {
            for (int i = 0; i < baseCfg.Stages.Count && !ct.IsCancellationRequested; i++)
            {
                var c = baseCfg.Clone();
                c.Staged = false;
                c.Users = baseCfg.Stages[i];
                c.DurationSec = baseCfg.StageSec;
                c.RampSec = 0;          // el propio escalonado hace de rampa entre niveles
                c.MaxRequests = 0;

                StageIndex = i;
                CurrentUsers = c.Users;
                Current = new LoadTester(c);
                if (StageStarted != null) StageStarted(i, c.Users);

                var sw = Stopwatch.StartNew();
                try { await Current.RunAsync(ct); }
                catch (OperationCanceledException) { }
                sw.Stop();

                var r = Build(i, c.Users, sw.Elapsed.TotalSeconds, Current.Metrics.Get());
                results.Add(r);
                if (StageCompleted != null) StageCompleted(r);

                if (r.Broken && baseCfg.StopOnBreak) break;
            }
            Current = null;
        }

        StageResult Build(int index, int users, double seconds, Snapshot s)
        {
            var r = new StageResult
            {
                Index = index,
                Users = users,
                Seconds = seconds,
                Total = s.Total,
                Ok = s.Ok,
                HttpErrors = s.HttpErrors,
                TransportErrors = s.TransportErrors,
                Bytes = s.Bytes,
                Rps = s.Total / Math.Max(seconds, 0.001),
                Avg = s.Avg,
                P50 = s.P50,
                P90 = s.P90,
                P95 = s.P95,
                P99 = s.P99,
                Max = s.Max,
            };
            if (baseCfg.BreakErrorPct > 0 && r.ErrorPct > baseCfg.BreakErrorPct)
            {
                r.Broken = true;
                r.BreakReason = r.ErrorPct.ToString("0.0") + " % de errores (umbral " + baseCfg.BreakErrorPct.ToString("0.#") + " %)";
            }
            else if (baseCfg.BreakP90Ms > 0 && r.P90 > baseCfg.BreakP90Ms)
            {
                r.Broken = true;
                r.BreakReason = "p90 " + r.P90.ToString("0") + " ms (umbral " + baseCfg.BreakP90Ms.ToString("0") + " ms)";
            }
            return r;
        }
    }
}
