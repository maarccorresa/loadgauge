using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Loadgauge
{
    class MainForm : Form
    {
        readonly TextBox txtUrl = new TextBox();
        readonly ComboBox cboMethod = new ComboBox();
        readonly NumericUpDown numUsers = Num(1, 100000, 50);
        readonly NumericUpDown numDuration = Num(0, 86400, 30);
        readonly NumericUpDown numRamp = Num(0, 3600, 5);
        readonly NumericUpDown numTimeout = Num(1, 600, 20);
        readonly CheckBox chkRedirect = new CheckBox();
        readonly CheckBox chkDecompress = new CheckBox();
        readonly CheckBox chkCert = new CheckBox();
        readonly CheckBox chkStaged = new CheckBox();
        readonly TextBox txtStages = new TextBox();
        readonly NumericUpDown numStageSec = Num(1, 3600, 15);
        readonly NumericUpDown numBreakErr = Num(0, 100, 2);
        readonly TextBox txtHeaders = new TextBox();
        readonly TextBox txtBody = new TextBox();
        readonly TextBox txtContentType = new TextBox();
        readonly TextBox txtProxies = new TextBox();
        readonly FlatButton btnStart = new FlatButton();
        readonly FlatButton btnExport = new FlatButton();
        readonly LiveChart chart = new LiveChart();
        readonly ListView lvStats = new ListView();
        readonly ListView lvStatus = new ListView();
        readonly TextBox txtLog = new TextBox();
        readonly ToolStripStatusLabel stState = new ToolStripStatusLabel();
        readonly System.Windows.Forms.Timer uiTimer = new System.Windows.Forms.Timer();

        // Tarjetas de indicadores (KPIs)
        readonly StatCard cardTotal = new StatCard("Peticiones");
        readonly StatCard cardAvg   = new StatCard("RPS media");
        readonly StatCard cardRps   = new StatCard("RPS actual");
        readonly StatCard cardP90   = new StatCard("Latencia p90");
        readonly StatCard cardOk    = new StatCard("Correctas");
        readonly StatCard cardErr   = new StatCard("Errores");

        LoadTester tester;
        StagedTester staged;
        CancellationTokenSource cts;
        Stopwatch clock;
        long lastTotal;
        double lastElapsed;
        double stageStartElapsed;
        const float scale = 1f;   // unidades de diseño; el escalado DPI real lo aplica AutoScaleMode.Dpi
        readonly List<Snapshot> history = new List<Snapshot>();
        readonly List<double> secondsAxis = new List<double>();
        Config preset;
        bool autoStart;

        static NumericUpDown Num(int min, int max, int val)
        {
            var n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max; n.Value = val;
            n.Width = 82; n.TextAlign = HorizontalAlignment.Right;
            return n;
        }

        public MainForm()
        {
            Text = "Loadgauge";
            Font = Theme.Base;
            BackColor = Theme.Bg;
            ClientSize = new Size(1200, 800);
            MinimumSize = new Size(960, 680);
            StartPosition = FormStartPosition.CenterScreen;
            // La app es DPI-aware (ver data/app.manifest): dejamos que AutoScaleMode.Dpi haga
            // UN único escalado. Los tamaños del código van en "unidades de diseño" (scale = 1).
            AutoScaleMode = AutoScaleMode.Dpi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var header = BuildHeader();
            var banner = BuildBanner();
            var cfgCard = BuildConfigCard();
            var kpis = BuildKpiStrip();

            var split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Horizontal;
            split.BackColor = Theme.Bg;
            split.SplitterWidth = 4;
            split.Panel1.Padding = new Padding(16, 4, 16, 8);
            split.Panel2.Padding = new Padding(16, 8, 16, 12);
            split.Panel1MinSize = 160;
            split.Panel2MinSize = 140;
            split.Panel1.Controls.Add(BuildResultsTop());
            split.Panel2.Controls.Add(BuildResultsBottom());

            var ss = new StatusStrip();
            ss.BackColor = Theme.Surface;
            ss.SizingGrip = false;
            stState.Spring = true;
            stState.TextAlign = ContentAlignment.MiddleLeft;
            stState.ForeColor = Theme.TextMuted;
            stState.Font = Theme.Base;
            stState.Text = "Listo.";
            ss.Items.Add(stState);

            // Orden de apilado: el último "Top" añadido queda más arriba.
            Controls.Add(split);
            Controls.Add(ss);
            Controls.Add(kpis);
            Controls.Add(cfgCard);
            Controls.Add(banner);
            Controls.Add(header);

            uiTimer.Interval = 500;
            uiTimer.Tick += OnTick;
            btnStart.Click += OnStartStop;
            btnExport.Click += delegate { Export(); };
            FormClosing += delegate { if (cts != null) cts.Cancel(); };

            Shown += delegate
            {
                try { split.SplitterDistance = (int)(300 * scale); } catch { }
            };
        }

        /// <summary>Abre la ventana con una configuración ya puesta y, si se pide, arranca sola.</summary>
        public MainForm(Config cfg, bool start) : this()
        {
            preset = cfg;
            autoStart = start;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (preset == null) return;
            txtUrl.Text = preset.Url;
            cboMethod.SelectedItem = preset.Method.ToUpperInvariant();
            if (cboMethod.SelectedItem == null) cboMethod.SelectedIndex = 0;
            numUsers.Value = Clamp(preset.Users, numUsers);
            numDuration.Value = Clamp(preset.DurationSec, numDuration);
            numRamp.Value = Clamp(preset.RampSec, numRamp);
            numTimeout.Value = Clamp(preset.TimeoutSec, numTimeout);
            chkRedirect.Checked = preset.FollowRedirects;
            chkCert.Checked = preset.IgnoreCertErrors;
            txtBody.Text = preset.Body;
            if (!string.IsNullOrEmpty(preset.ContentType)) txtContentType.Text = preset.ContentType;
            if (preset.Headers.Count > 0)
                txtHeaders.Text = string.Join(Environment.NewLine, preset.Headers.Select(h => h.Key + ": " + h.Value));
            if (preset.Proxies.Count > 0)
                txtProxies.Text = string.Join(Environment.NewLine, preset.Proxies);
            chkStaged.Checked = preset.Staged;
            if (preset.Staged)
            {
                if (preset.Stages.Count > 0) txtStages.Text = string.Join(", ", preset.Stages);
                numStageSec.Value = Clamp(preset.StageSec, numStageSec);
                numBreakErr.Value = (decimal)Math.Max(0, Math.Min(100, preset.BreakErrorPct));
            }
            ApplyStagedMode();
            if (autoStart) BeginInvoke((MethodInvoker)delegate { OnStartStop(this, EventArgs.Empty); });
        }

        static decimal Clamp(int v, NumericUpDown n)
        {
            if (v < n.Minimum) return n.Minimum;
            if (v > n.Maximum) return n.Maximum;
            return v;
        }

        // ------------------------------------------------------------------ construcción de la interfaz

        Control BuildHeader()
        {
            var h = new Panel();
            h.Dock = DockStyle.Top;
            h.Height = 62;
            h.BackColor = Theme.HeaderBg;
            h.Padding = new Padding(20, 9, 20, 6);

            // Etiquetas apiladas con docking (sin coordenadas fijas que se pisen al escalar).
            var sub = new Label();
            sub.Dock = DockStyle.Top;
            sub.AutoSize = false;
            sub.Height = 18;
            sub.Text = "Mide cuánta carga aguanta tu servidor: RPS, latencia y punto de rotura.";
            sub.Font = Theme.Sub;
            sub.ForeColor = Theme.HeaderSub;
            sub.BackColor = Color.Transparent;
            sub.TextAlign = ContentAlignment.TopLeft;

            var title = new Label();
            title.Dock = DockStyle.Top;
            title.AutoSize = false;
            title.Height = 28;
            title.Text = "Loadgauge";
            title.Font = Theme.H1;
            title.ForeColor = Color.White;
            title.BackColor = Color.Transparent;
            title.TextAlign = ContentAlignment.TopLeft;

            h.Controls.Add(sub);
            h.Controls.Add(title);
            h.Paint += delegate (object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Theme.HeaderAccent, 3f))
                    e.Graphics.DrawLine(pen, 0, h.Height - 2, h.Width, h.Height - 2);
            };
            return h;
        }

        Control BuildBanner()
        {
            var b = new Panel();
            b.Dock = DockStyle.Top;
            b.Height = (int)(30 * scale);
            b.BackColor = Theme.AmberBg;
            var lbl = new Label();
            lbl.Dock = DockStyle.Fill;
            lbl.Text = "   ⚠  Úsalo solo contra servidores tuyos o con permiso por escrito del dueño. Saturar un sitio ajeno es un delito (DoS).";
            lbl.ForeColor = Theme.Amber;
            lbl.BackColor = Color.Transparent;
            lbl.Font = Theme.Semi;
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            b.Controls.Add(lbl);
            b.Paint += delegate (object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Theme.AmberBorder))
                    e.Graphics.DrawLine(pen, 0, b.Height - 1, b.Width, b.Height - 1);
            };
            return b;
        }

        Control BuildConfigCard()
        {
            var card = new Card("Configuración de la prueba");
            card.Dock = DockStyle.Top;
            card.AutoSize = true;
            card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            card.Margin = new Padding(0);

            var stack = new FlowLayoutPanel();
            stack.Dock = DockStyle.Top;
            stack.AutoSize = true;
            stack.FlowDirection = FlowDirection.TopDown;
            stack.WrapContents = false;
            stack.BackColor = Theme.Surface;

            var row1 = Flow();
            txtUrl.Width = (int)(380 * scale);
            txtUrl.Text = "http://localhost:8080/";
            UiKit.StyleInput(txtUrl);
            cboMethod.DropDownStyle = ComboBoxStyle.DropDownList;
            cboMethod.Items.AddRange(new object[] { "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD" });
            cboMethod.SelectedIndex = 0;
            cboMethod.Width = 86;
            UiKit.StyleInput(cboMethod);
            foreach (var n in new[] { numUsers, numDuration, numRamp, numTimeout }) UiKit.StyleInput(n);
            AddField(row1, "URL", txtUrl);
            AddField(row1, "Método", cboMethod);
            AddField(row1, "Usuarios", numUsers);
            AddField(row1, "Duración (s)", numDuration);
            AddField(row1, "Rampa (s)", numRamp);
            AddField(row1, "Timeout (s)", numTimeout);

            var row2 = Flow();
            StyleCheck(chkDecompress, "Descomprimir (gzip)", true);
            StyleCheck(chkRedirect, "Seguir redirecciones", false);
            StyleCheck(chkCert, "Ignorar errores de certificado", false);
            btnStart.Text = "▶   Iniciar prueba";
            btnStart.Fill = Theme.Green; btnStart.Hover = Theme.GreenDark;
            btnStart.Size = new Size((int)(150 * scale), (int)(34 * scale));
            btnStart.Margin = new Padding(18, 6, 8, 3);
            btnExport.Text = "Exportar informe…";
            btnExport.Secondary = true;
            btnExport.Size = new Size((int)(140 * scale), (int)(34 * scale));
            btnExport.Margin = new Padding(0, 6, 6, 3);
            row2.Controls.Add(chkDecompress);
            row2.Controls.Add(chkRedirect);
            row2.Controls.Add(chkCert);
            row2.Controls.Add(btnStart);
            row2.Controls.Add(btnExport);

            // Fila de escalones de carga
            var rowStaged = Flow();
            StyleCheck(chkStaged, "Escalones de carga (sube usuarios por niveles y busca el punto de rotura)", false);
            chkStaged.Margin = new Padding(0, 6, 18, 2);
            chkStaged.CheckedChanged += delegate { ApplyStagedMode(); };
            txtStages.Width = (int)(220 * scale);
            txtStages.Text = "10, 25, 50, 100, 200";
            UiKit.StyleInput(txtStages);
            foreach (var n in new[] { numStageSec, numBreakErr }) UiKit.StyleInput(n);
            var stageFields = Flow();
            AddField(stageFields, "Niveles de usuarios (ej. 10,25,50 o 10-200/5)", txtStages);
            AddField(stageFields, "Seg. por nivel", numStageSec);
            AddField(stageFields, "Parar si errores superan (%)", numBreakErr);
            var stagedStack = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Surface, Margin = new Padding(0) };
            stagedStack.Controls.Add(chkStaged);
            stagedStack.Controls.Add(stageFields);
            rowStaged.Controls.Add(stagedStack);

            var adv = Flow();
            txtHeaders.Width = (int)(320 * scale);
            txtHeaders.Multiline = true;
            txtHeaders.Height = (int)(46 * scale);
            txtHeaders.ScrollBars = ScrollBars.Vertical;
            UiKit.StyleInput(txtHeaders);
            txtBody.Width = (int)(320 * scale);
            txtBody.Multiline = true;
            txtBody.Height = (int)(46 * scale);
            txtBody.ScrollBars = ScrollBars.Vertical;
            UiKit.StyleInput(txtBody);
            txtContentType.Width = (int)(170 * scale);
            txtContentType.Text = "application/json";
            UiKit.StyleInput(txtContentType);
            txtProxies.Width = (int)(260 * scale);
            txtProxies.Multiline = true;
            txtProxies.Height = (int)(46 * scale);
            txtProxies.ScrollBars = ScrollBars.Vertical;
            txtProxies.Text = "";
            UiKit.StyleInput(txtProxies);
            AddField(adv, "Cabeceras (una por línea · Nombre: valor)", txtHeaders);
            AddField(adv, "Cuerpo (POST/PUT)", txtBody);
            AddField(adv, "Content-Type", txtContentType);
            AddField(adv, "Proxies propios (uno por línea · http://host:puerto)", txtProxies);

            stack.Controls.Add(row1);
            stack.Controls.Add(row2);
            stack.Controls.Add(rowStaged);
            stack.Controls.Add(adv);
            card.Controls.Add(stack);
            ApplyStagedMode();
            return card;
        }

        // Activa/desactiva los campos según el modo (escalones vs. prueba simple).
        void ApplyStagedMode()
        {
            bool st = chkStaged.Checked;
            txtStages.Enabled = st;
            numStageSec.Enabled = st;
            numBreakErr.Enabled = st;
            // En escalones, el nº de usuarios y la duración los marcan los niveles.
            numUsers.Enabled = !st;
            numDuration.Enabled = !st;
            numRamp.Enabled = !st;
        }

        Control BuildKpiStrip()
        {
            var t = new TableLayoutPanel();
            t.Dock = DockStyle.Top;
            t.Height = (int)(94 * scale);
            t.ColumnCount = 6;
            t.RowCount = 1;
            t.BackColor = Theme.Bg;
            t.Padding = new Padding(11, 10, 11, 2);
            for (int i = 0; i < 6; i++) t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 6));
            var cards = new[] { cardTotal, cardAvg, cardRps, cardP90, cardOk, cardErr };
            cardOk.Set("—", Theme.Green);
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i].Dock = DockStyle.Fill;
                cards[i].Margin = new Padding(5, 0, 5, 0);
                t.Controls.Add(cards[i], i, 0);
            }
            return t;
        }

        FlowLayoutPanel Flow()
        {
            var f = new FlowLayoutPanel();
            f.AutoSize = true;
            f.WrapContents = true;
            f.BackColor = Theme.Surface;
            f.Margin = new Padding(0, 0, 0, 4);
            return f;
        }

        void StyleCheck(CheckBox c, string text, bool chk)
        {
            c.Text = text;
            c.Checked = chk;
            c.AutoSize = true;
            c.ForeColor = Theme.Text;
            c.Font = Theme.Base;
            c.BackColor = Color.Transparent;
            c.Margin = new Padding(0, 9, 18, 3);
        }

        void AddField(FlowLayoutPanel row, string label, Control c)
        {
            var p = new FlowLayoutPanel();
            p.AutoSize = true;
            p.FlowDirection = FlowDirection.TopDown;
            p.Margin = new Padding(0, 0, 16, 4);
            p.BackColor = Theme.Surface;
            var l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.ForeColor = Theme.TextMuted;
            l.Font = Theme.Small;
            l.BackColor = Color.Transparent;
            l.Margin = new Padding(1, 0, 0, 3);
            p.Controls.Add(l);
            p.Controls.Add(c);
            row.Controls.Add(p);
        }

        Control BuildResultsTop()
        {
            var t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 2;
            t.RowCount = 1;
            t.BackColor = Theme.Bg;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 320 * scale));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            lvStats.View = View.Details;
            lvStats.Dock = DockStyle.Fill;
            UiKit.StyleListView(lvStats, true);
            lvStats.Columns.Add("Métrica", (int)(150 * scale));
            lvStats.Columns.Add("Valor", (int)(94 * scale));
            foreach (var m in new[] { "Peticiones", "Correctas (2xx/3xx)", "Errores HTTP (4xx/5xx)",
                "Errores de red", "RPS (actual)", "RPS (media)", "Latencia media", "Latencia mín",
                "p50", "p90", "p95", "p99", "Latencia máx", "Datos recibidos", "Usuarios activos", "Transcurrido" })
                lvStats.Items.Add(new ListViewItem(new[] { m, "—" }));

            var detailCard = new Card("Métricas en detalle");
            detailCard.Dock = DockStyle.Fill;
            detailCard.Margin = new Padding(0, 4, 10, 4);
            detailCard.Controls.Add(lvStats);

            chart.Dock = DockStyle.Fill;
            var chartCard = new Card("RPS y latencia p90 en el tiempo");
            chartCard.Dock = DockStyle.Fill;
            chartCard.Margin = new Padding(0, 4, 0, 4);
            chartCard.Controls.Add(chart);

            t.Controls.Add(detailCard, 0, 0);
            t.Controls.Add(chartCard, 1, 0);
            return t;
        }

        Control BuildResultsBottom()
        {
            var t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 2;
            t.BackColor = Theme.Bg;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 320 * scale));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            lvStatus.View = View.Details;
            lvStatus.Dock = DockStyle.Fill;
            UiKit.StyleListView(lvStatus, false);
            lvStatus.Columns.Add("Código / error", (int)(166 * scale));
            lvStatus.Columns.Add("Cantidad", (int)(88 * scale));
            var statusCard = new Card("Respuestas por código");
            statusCard.Dock = DockStyle.Fill;
            statusCard.Margin = new Padding(0, 4, 10, 0);
            statusCard.Controls.Add(lvStatus);

            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Both;
            txtLog.WordWrap = false;
            txtLog.Dock = DockStyle.Fill;
            txtLog.Font = Theme.Mono;
            txtLog.BorderStyle = BorderStyle.None;
            txtLog.BackColor = Theme.Surface;
            txtLog.ForeColor = Theme.Text;
            var logCard = new Card("Registro");
            logCard.Dock = DockStyle.Fill;
            logCard.Margin = new Padding(0, 4, 0, 0);
            logCard.Controls.Add(txtLog);

            t.Controls.Add(statusCard, 0, 0);
            t.Controls.Add(logCard, 1, 0);
            return t;
        }

        // ------------------------------------------------------------------ ejecución

        Config ReadConfig()
        {
            var c = new Config();
            c.Url = txtUrl.Text;
            c.Method = cboMethod.SelectedItem.ToString();
            c.Users = (int)numUsers.Value;
            c.DurationSec = (int)numDuration.Value;
            c.RampSec = (int)numRamp.Value;
            c.TimeoutSec = (int)numTimeout.Value;
            c.FollowRedirects = chkRedirect.Checked;
            c.Decompress = chkDecompress.Checked;
            c.IgnoreCertErrors = chkCert.Checked;
            c.Body = txtBody.Text;
            c.ContentType = txtContentType.Text;
            foreach (var raw in txtHeaders.Lines)
            {
                var line = raw.Trim();
                int i = line.IndexOf(':');
                if (i > 0) c.Headers.Add(new KeyValuePair<string, string>(line.Substring(0, i).Trim(), line.Substring(i + 1).Trim()));
            }
            foreach (var raw in txtProxies.Lines)
                if (!string.IsNullOrWhiteSpace(raw)) c.Proxies.Add(raw.Trim());
            c.Staged = chkStaged.Checked;
            if (c.Staged)
            {
                c.Stages = Config.ParseStages(txtStages.Text);
                c.StageSec = (int)numStageSec.Value;
                c.BreakErrorPct = (double)numBreakErr.Value;
            }
            return c;
        }

        async void OnStartStop(object sender, EventArgs e)
        {
            if (cts != null) { cts.Cancel(); btnStart.Enabled = false; stState.Text = "Deteniendo…"; return; }

            var cfg = ReadConfig();
            string err = cfg.Validate();
            if (err != null) { MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            var host = new Uri(cfg.Url.Trim()).Host;
            if (!IsLocal(host))
            {
                string cuantos = cfg.Staged ? "hasta " + cfg.Stages.Max() + " usuarios (por niveles)" : cfg.Users + " usuarios";
                var r = MessageBox.Show(this,
                    "Vas a lanzar " + cuantos + " contra:\n\n" + host +
                    "\n\nConfirma que este servidor es TUYO o que tienes permiso por escrito del dueño para probarlo.\n" +
                    "Hacer esto contra un sitio ajeno sin permiso es un delito.\n\n¿Continuar?",
                    "Confirmar objetivo", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.Yes) return;
            }

            tester = null;
            staged = null;
            cts = new CancellationTokenSource();
            history.Clear();
            secondsAxis.Clear();
            chart.Clear();
            lastTotal = 0;
            lastElapsed = 0;
            stageStartElapsed = 0;
            clock = Stopwatch.StartNew();
            SetRunning(true);
            uiTimer.Start();

            if (cfg.Staged) await RunStaged(cfg);
            else await RunSingle(cfg);
        }

        async Task RunSingle(Config cfg)
        {
            tester = new LoadTester(cfg);
            staged = null;
            Log("──── Prueba iniciada: " + cfg.Method + " " + cfg.Url + " · " + cfg.Users + " usuarios · " +
                (cfg.DurationSec > 0 ? cfg.DurationSec + " s" : "sin límite") + " · rampa " + cfg.RampSec + " s" +
                (cfg.Proxies.Count > 0 ? " · " + cfg.Proxies.Count + " proxies (round-robin)" : "") + " ────");
            try
            {
                await tester.RunAsync(cts.Token);
            }
            catch (Exception ex)
            {
                Log("Error: " + ex.Message);
            }
            finally
            {
                uiTimer.Stop();
                clock.Stop();
                Refresh(tester.Metrics.Get(), 0, true);
                SetRunning(false);
                cts.Dispose();
                cts = null;
                var s = tester.Metrics.Get();
                Log("──── Prueba terminada: " + s.Total.ToString("N0") + " peticiones en " +
                    clock.Elapsed.TotalSeconds.ToString("0.0") + " s · " +
                    (s.Total / Math.Max(clock.Elapsed.TotalSeconds, 0.001)).ToString("0") + " RPS media · " +
                    s.Errors.ToString("N0") + " errores ────");
                stState.Text = "Terminado. " + s.Total.ToString("N0") + " peticiones, " +
                    (s.Total / Math.Max(clock.Elapsed.TotalSeconds, 0.001)).ToString("0") + " RPS media.";
            }
        }

        async Task RunStaged(Config cfg)
        {
            staged = new StagedTester(cfg);
            Log("──── Escalones iniciados: " + cfg.Method + " " + cfg.Url + " · niveles " + string.Join(", ", cfg.Stages) +
                " usuarios · " + cfg.StageSec + " s/nivel · rotura > " + cfg.BreakErrorPct.ToString("0.#") + " % errores ────");
            Log(string.Format("{0,-9}{1,9}{2,8}{3,8}{4,8}{5,8}", "Usuarios", "RPS", "p50", "p90", "p99", "Err%"));

            staged.StageStarted = (idx, users) =>
            {
                tester = staged.Current;       // la vista en vivo mira el nivel actual
                lastTotal = 0;
                stageStartElapsed = clock.Elapsed.TotalSeconds;
                chart.AddMarker();             // línea divisoria entre niveles
                stState.Text = "Nivel " + (idx + 1) + "/" + cfg.Stages.Count + ": " + users + " usuarios…";
            };
            staged.StageCompleted = r =>
            {
                Log(string.Format("{0,-9}{1,9:N0}{2,7:0}ms{3,7:0}ms{4,7:0}ms{5,7:0.0}%{6}",
                    r.Users, r.Rps, r.P50, r.P90, r.P99, r.ErrorPct, r.Broken ? "   ← ROTURA (" + r.BreakReason + ")" : ""));
            };

            try
            {
                await staged.RunAsync(cts.Token);
            }
            catch (Exception ex)
            {
                Log("Error: " + ex.Message);
            }
            finally
            {
                uiTimer.Stop();
                clock.Stop();
                if (tester != null) Refresh(tester.Metrics.Get(), 0, true);
                SetRunning(false);
                cts.Dispose();
                cts = null;

                var bp = staged.BreakPoint;
                var best = staged.BestThroughput;
                if (bp != null) Log("──── Punto de rotura: desde " + bp.Users + " usuarios (" + bp.BreakReason + ") ────");
                else Log("──── Sin rotura en los niveles probados ────");
                if (best != null)
                    Log("Mejor caudal útil: " + best.Rps.ToString("N0") + " RPS con " + best.Users + " usuarios (p90 " +
                        best.P90.ToString("0") + " ms, " + best.ErrorPct.ToString("0.0") + " % errores).");
                stState.Text = bp != null
                    ? "Rotura desde " + bp.Users + " usuarios. Mejor caudal: " + (best != null ? best.Rps.ToString("N0") + " RPS" : "—") + "."
                    : "Sin rotura. Mejor caudal: " + (best != null ? best.Rps.ToString("N0") + " RPS con " + best.Users + " usuarios." : "—");
            }
        }

        void SetRunning(bool running)
        {
            btnStart.Enabled = true;
            btnStart.Text = running ? "■   Detener" : "▶   Iniciar prueba";
            btnStart.Fill = running ? Theme.Red : Theme.Green;
            btnStart.Hover = running ? Theme.RedDark : Theme.GreenDark;
            btnStart.Invalidate();
            foreach (Control c in new Control[] { txtUrl, cboMethod, numTimeout,
                chkRedirect, chkDecompress, chkCert, txtHeaders, txtBody, txtContentType, txtProxies,
                chkStaged, txtStages, numStageSec, numBreakErr, numUsers, numDuration, numRamp })
                c.Enabled = !running;
            if (!running) ApplyStagedMode();   // reponer el habilitado según el modo
        }

        void OnTick(object sender, EventArgs e)
        {
            if (tester == null) return;
            var s = tester.Metrics.Get();
            double elapsed = clock.Elapsed.TotalSeconds;
            double dt = elapsed - lastElapsed;
            double rps = dt > 0 ? (s.Total - lastTotal) / dt : 0;
            lastTotal = s.Total;
            lastElapsed = elapsed;
            chart.Add(rps, s.P90);
            history.Add(s);
            secondsAxis.Add(elapsed);
            Refresh(s, rps, false);
        }

        void Refresh(Snapshot s, double rps, bool final)
        {
            double elapsed = clock.Elapsed.TotalSeconds;
            // En escalones, la media de RPS es la del nivel actual, no la del total acumulado.
            double avgElapsed = staged != null ? Math.Max(0.001, elapsed - stageStartElapsed) : elapsed;
            double avgRps = s.Total / Math.Max(avgElapsed, 0.001);

            // Tarjetas de indicadores
            cardTotal.Set(s.Total.ToString("N0"));
            cardAvg.Set(avgRps.ToString("N0"));
            cardRps.Set(final ? "—" : rps.ToString("N0"));
            cardP90.Set(Ms(s.P90));
            cardOk.Set(s.Ok.ToString("N0"), Theme.Green);
            cardErr.Set(s.Errors.ToString("N0"), s.Errors > 0 ? Theme.Red : Theme.Text);

            var v = new[]
            {
                s.Total.ToString("N0"),
                s.Ok.ToString("N0"),
                s.HttpErrors.ToString("N0"),
                s.TransportErrors.ToString("N0"),
                final ? "—" : rps.ToString("N0"),
                avgRps.ToString("N0"),
                Ms(s.Avg), Ms(s.Min), Ms(s.P50), Ms(s.P90), Ms(s.P95), Ms(s.P99), Ms(s.Max),
                Bytes(s.Bytes),
                (tester != null ? tester.ActiveUsers : 0).ToString(),
                elapsed.ToString("0.0") + " s"
            };
            lvStats.BeginUpdate();
            for (int i = 0; i < v.Length && i < lvStats.Items.Count; i++)
                lvStats.Items[i].SubItems[1].Text = v[i];
            lvStats.Items[2].ForeColor = s.HttpErrors > 0 ? Theme.Red : Theme.Text;
            lvStats.Items[3].ForeColor = s.TransportErrors > 0 ? Theme.Red : Theme.Text;
            lvStats.EndUpdate();

            lvStatus.BeginUpdate();
            lvStatus.Items.Clear();
            foreach (var kv in s.Status.OrderBy(k => k.Key))
            {
                var it = new ListViewItem(new[] { kv.Key + "  " + Reason(kv.Key), kv.Value.ToString("N0") });
                if (kv.Key >= 500) it.ForeColor = Theme.Red;
                else if (kv.Key >= 400) it.ForeColor = Theme.Amber;
                else it.ForeColor = Theme.Green;
                lvStatus.Items.Add(it);
            }
            foreach (var kv in s.ErrorKinds.OrderByDescending(k => k.Value))
            {
                var it = new ListViewItem(new[] { "⚠  " + kv.Key, kv.Value.ToString("N0") });
                it.ForeColor = Theme.Red;
                lvStatus.Items.Add(it);
            }
            lvStatus.EndUpdate();

            if (!final)
                stState.Text = "En ejecución · " + s.Total.ToString("N0") + " peticiones · " +
                    rps.ToString("0") + " RPS · p90 " + Ms(s.P90) + " · " + s.Errors.ToString("N0") + " errores";
        }

        // ------------------------------------------------------------------ informe

        void Export()
        {
            bool stagedDone = staged != null && staged.Results.Count > 0;
            if (history.Count == 0 && tester == null && !stagedDone)
            {
                MessageBox.Show(this, "Ejecuta una prueba primero.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = stagedDone
                    ? "Informe de texto (*.txt)|*.txt|CSV por nivel (*.csv)|*.csv"
                    : "Informe de texto (*.txt)|*.txt|CSV por segundo (*.csv)|*.csv";
                dlg.FileName = (stagedDone ? "escalones-" : "carga-") + DateTime.Now.ToString("yyyyMMdd-HHmm");
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string content = dlg.FilterIndex == 2
                        ? (stagedDone ? BuildStagedCsv() : BuildCsv())
                        : (stagedDone ? BuildStagedReport() : BuildReport());
                    File.WriteAllText(dlg.FileName, content, new UTF8Encoding(true));
                    Log("Informe guardado en " + dlg.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "No se pudo guardar:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        string BuildStagedCsv()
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

        string BuildStagedReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== Informe de prueba por escalones ===");
            sb.AppendLine("Fecha:   " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
            sb.AppendLine("URL:     " + cboMethod.SelectedItem + " " + txtUrl.Text);
            sb.AppendLine("Niveles: " + txtStages.Text + " · " + numStageSec.Value + " s por nivel");
            sb.AppendLine();
            sb.AppendLine(string.Format("{0,-9}{1,9}{2,8}{3,8}{4,8}{5,8}  estado", "Usuarios", "RPS", "p50", "p90", "p99", "Err%"));
            foreach (var r in staged.Results)
                sb.AppendLine(string.Format("{0,-9}{1,9:N0}{2,7:0}ms{3,7:0}ms{4,7:0}ms{5,7:0.0}%  {6}",
                    r.Users, r.Rps, r.P50, r.P90, r.P99, r.ErrorPct, r.Broken ? "ROTURA (" + r.BreakReason + ")" : "ok"));
            sb.AppendLine();
            var bp = staged.BreakPoint;
            sb.AppendLine(bp != null ? "Punto de rotura: " + bp.Users + " usuarios (" + bp.BreakReason + ")."
                                     : "Sin rotura en los niveles probados.");
            var best = staged.BestThroughput;
            if (best != null) sb.AppendLine("Mejor caudal: " + best.Rps.ToString("N0") + " RPS con " + best.Users + " usuarios.");
            return sb.ToString();
        }

        string BuildCsv()
        {
            var sb = new StringBuilder();
            sb.AppendLine("segundo;peticiones_acum;correctas;errores_http;errores_red;p50_ms;p90_ms;p99_ms;media_ms");
            for (int i = 0; i < history.Count; i++)
            {
                var s = history[i];
                sb.AppendLine(string.Join(";", new[]
                {
                    secondsAxis[i].ToString("0.0", CultureInfo.InvariantCulture),
                    s.Total.ToString(), s.Ok.ToString(), s.HttpErrors.ToString(), s.TransportErrors.ToString(),
                    s.P50.ToString("0.0", CultureInfo.InvariantCulture),
                    s.P90.ToString("0.0", CultureInfo.InvariantCulture),
                    s.P99.ToString("0.0", CultureInfo.InvariantCulture),
                    s.Avg.ToString("0.0", CultureInfo.InvariantCulture)
                }));
            }
            return sb.ToString();
        }

        string BuildReport()
        {
            var s = tester != null ? tester.Metrics.Get() : new Snapshot();
            double elapsed = clock != null ? clock.Elapsed.TotalSeconds : 0;
            var sb = new StringBuilder();
            sb.AppendLine("=== Informe de prueba de carga ===");
            sb.AppendLine("Fecha:        " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
            sb.AppendLine("URL:          " + txtUrl.Text);
            sb.AppendLine("Método:       " + cboMethod.SelectedItem);
            sb.AppendLine("Usuarios:     " + numUsers.Value + "   Rampa: " + numRamp.Value + " s   Timeout: " + numTimeout.Value + " s");
            sb.AppendLine("Duración:     " + elapsed.ToString("0.0") + " s");
            sb.AppendLine();
            sb.AppendLine("Peticiones:   " + s.Total.ToString("N0"));
            sb.AppendLine("Correctas:    " + s.Ok.ToString("N0"));
            sb.AppendLine("Errores HTTP: " + s.HttpErrors.ToString("N0"));
            sb.AppendLine("Errores red:  " + s.TransportErrors.ToString("N0"));
            sb.AppendLine("RPS media:    " + (s.Total / Math.Max(elapsed, 0.001)).ToString("N1"));
            sb.AppendLine("Datos:        " + Bytes(s.Bytes));
            sb.AppendLine();
            sb.AppendLine("Latencia (ms):  media " + s.Avg.ToString("0.0") + "   mín " + s.Min.ToString("0.0") +
                "   p50 " + s.P50.ToString("0.0") + "   p90 " + s.P90.ToString("0.0") +
                "   p95 " + s.P95.ToString("0.0") + "   p99 " + s.P99.ToString("0.0") + "   máx " + s.Max.ToString("0.0"));
            sb.AppendLine();
            sb.AppendLine("Respuestas por código:");
            foreach (var kv in s.Status.OrderBy(k => k.Key)) sb.AppendLine("  " + kv.Key + " " + Reason(kv.Key) + ": " + kv.Value.ToString("N0"));
            if (s.ErrorKinds.Count > 0)
            {
                sb.AppendLine("Errores de red:");
                foreach (var kv in s.ErrorKinds.OrderByDescending(k => k.Value)) sb.AppendLine("  " + kv.Key + ": " + kv.Value.ToString("N0"));
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ utilidades

        static bool IsLocal(string host)
        {
            host = host.ToLowerInvariant();
            if (host == "localhost" || host == "127.0.0.1" || host == "::1" || host.EndsWith(".local") || host.EndsWith(".localhost")) return true;
            System.Net.IPAddress ip;
            if (System.Net.IPAddress.TryParse(host, out ip))
            {
                var b = ip.GetAddressBytes();
                if (b.Length == 4)
                    return b[0] == 10 || b[0] == 127 || (b[0] == 192 && b[1] == 168) ||
                           (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 169 && b[1] == 254);
                if (b.Length == 16) return (b[0] & 0xFE) == 0xFC || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80);
            }
            return false;
        }

        static string Ms(double v) { return v <= 0 ? "—" : v < 10 ? v.ToString("0.00") + " ms" : v.ToString("0") + " ms"; }

        static string Bytes(long n)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            double v = n; int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString(i == 0 ? "0" : "0.0") + " " + u[i];
        }

        static string Reason(int code)
        {
            switch (code)
            {
                case 200: return "OK";
                case 201: return "Created";
                case 204: return "No Content";
                case 301: return "Moved";
                case 302: return "Found";
                case 304: return "Not Modified";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 429: return "Too Many Requests";
                case 500: return "Server Error";
                case 502: return "Bad Gateway";
                case 503: return "Unavailable";
                case 504: return "Gateway Timeout";
                default: return "";
            }
        }

        void Log(string msg)
        {
            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine);
        }
    }
}
