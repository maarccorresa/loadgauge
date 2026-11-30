using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Loadgauge
{
    /// <summary>Foto instantánea de las métricas para mostrar en pantalla o exportar.</summary>
    class Snapshot
    {
        public long Total, Ok, HttpErrors, TransportErrors, Bytes;
        public double Min, Avg, Max, P50, P90, P95, P99;
        public Dictionary<int, long> Status = new Dictionary<int, long>();
        public Dictionary<string, long> ErrorKinds = new Dictionary<string, long>();

        public long Errors { get { return HttpErrors + TransportErrors; } }
    }

    /// <summary>
    /// Recolección de métricas sin bloqueos en el camino rápido: contadores con Interlocked
    /// e histograma de latencias (resolución 0,25 ms) para calcular percentiles de forma exacta.
    /// </summary>
    class Metrics
    {
        public const double BucketMs = 0.25;
        const int Buckets = 160000;             // 0,25 ms × 160000 = 40 s
        readonly long[] hist = new long[Buckets + 1];
        long total, ok, httpErr, transportErr, bytes, histCount;
        long sumMicros, minMicros = long.MaxValue, maxMicros;
        readonly object dictLock = new object();
        readonly Dictionary<int, long> status = new Dictionary<int, long>();
        readonly Dictionary<string, long> errorKinds = new Dictionary<string, long>();

        public long Total { get { return Interlocked.Read(ref total); } }
        public long Bytes { get { return Interlocked.Read(ref bytes); } }

        public void RecordResponse(int statusCode, double ms, long len)
        {
            Interlocked.Increment(ref total);
            if (len > 0) Interlocked.Add(ref bytes, len);
            if (statusCode >= 400) Interlocked.Increment(ref httpErr);
            else Interlocked.Increment(ref ok);
            AddLatency(ms);
            lock (dictLock) { long v; status.TryGetValue(statusCode, out v); status[statusCode] = v + 1; }
        }

        public void RecordError(string kind, double ms)
        {
            Interlocked.Increment(ref total);
            Interlocked.Increment(ref transportErr);
            if (ms > 0) AddLatency(ms);
            lock (dictLock) { long v; errorKinds.TryGetValue(kind, out v); errorKinds[kind] = v + 1; }
        }

        void AddLatency(double ms)
        {
            if (ms < 0) ms = 0;
            long micros = (long)(ms * 1000.0);
            Interlocked.Add(ref sumMicros, micros);
            Interlocked.Increment(ref histCount);
            Min(ref minMicros, micros);
            Max(ref maxMicros, micros);
            int idx = (int)(ms / BucketMs);
            if (idx > Buckets) idx = Buckets;
            Interlocked.Increment(ref hist[idx]);
        }

        static void Min(ref long loc, long val)
        {
            long cur;
            while (val < (cur = Interlocked.Read(ref loc)))
                if (Interlocked.CompareExchange(ref loc, val, cur) == cur) break;
        }

        static void Max(ref long loc, long val)
        {
            long cur;
            while (val > (cur = Interlocked.Read(ref loc)))
                if (Interlocked.CompareExchange(ref loc, val, cur) == cur) break;
        }

        public Snapshot Get()
        {
            var s = new Snapshot();
            s.Total = Interlocked.Read(ref total);
            s.Ok = Interlocked.Read(ref ok);
            s.HttpErrors = Interlocked.Read(ref httpErr);
            s.TransportErrors = Interlocked.Read(ref transportErr);
            s.Bytes = Interlocked.Read(ref bytes);
            long n = Interlocked.Read(ref histCount);
            if (n > 0)
            {
                s.Avg = Interlocked.Read(ref sumMicros) / 1000.0 / n;
                long mn = Interlocked.Read(ref minMicros);
                s.Min = mn == long.MaxValue ? 0 : mn / 1000.0;
                s.Max = Interlocked.Read(ref maxMicros) / 1000.0;
                s.P50 = Percentile(n, 50);
                s.P90 = Percentile(n, 90);
                s.P95 = Percentile(n, 95);
                s.P99 = Percentile(n, 99);
            }
            lock (dictLock)
            {
                s.Status = new Dictionary<int, long>(status);
                s.ErrorKinds = new Dictionary<string, long>(errorKinds);
            }
            return s;
        }

        double Percentile(long count, double p)
        {
            long target = (long)Math.Ceiling(p / 100.0 * count);
            if (target < 1) target = 1;
            long acc = 0;
            for (int i = 0; i <= Buckets; i++)
            {
                acc += Interlocked.Read(ref hist[i]);
                if (acc >= target) return (i + 1) * BucketMs;
            }
            return Buckets * BucketMs;
        }
    }
}
