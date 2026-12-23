namespace ForzaStudio
{
    using System;
    using System.Diagnostics;
    using System.IO;

    // Timing lines for the optimization work (handoff HANDOFF_OPTIMIZATIONS_2026-12-15, step 0):
    //   yyyy-MM-dd HH:mm:ss [perf] <operation> <what> <ms> [extra]
    // written to perf.log beside the exe. ForzaStudio.ini [App] Perf.Log=0 turns it off.
    // Viewport frames are summed and written once per second of redraws (avg / max ms of the draw calls,
    // Present excluded so vsync does not hide the cost).
    public static class PerfLog
    {
        private static readonly object gate = new object();
        private static int enabled = -1;

        public static bool Enabled
        {
            get
            {
                if (enabled < 0)
                {
                    enabled = AppSettings.Get("Perf.Log", "1") == "0" ? 0 : 1;
                }
                return enabled == 1;
            }
        }

        public static Stopwatch Start()
        {
            return Stopwatch.StartNew();
        }

        public static void Write(string operation, string what, Stopwatch watch, string extra = null)
        {
            if (watch == null)
            {
                return;
            }
            Write(operation, what, watch.Elapsed.TotalMilliseconds, extra);
        }

        public static void Write(string operation, string what, double ms, string extra = null)
        {
            if (!Enabled)
            {
                return;
            }
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss} [perf] {1} {2} {3:0.0}{4}\r\n", DateTime.Now, operation,
                string.IsNullOrEmpty(what) ? "-" : what.Replace(' ', '_'), ms, string.IsNullOrEmpty(extra) ? "" : " " + extra);
            try
            {
                lock (gate)
                {
                    File.AppendAllText(Path.Combine(System.Windows.Forms.Application.StartupPath, "perf.log"), line);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // ---- viewport frames ----
        private static int frames;
        private static double frameSum;
        private static double frameMax;
        private static readonly Stopwatch frameWindow = new Stopwatch();
        private static bool firstFramePending;
        private static string frameWhat;
        private static Stopwatch firstFrameWatch;

        // Called when a new model is shown: the next frame is logged on its own ("first frame" = texture upload etc.).
        public static void ModelShown(string what, Stopwatch sinceLoad)
        {
            frameWhat = what;
            firstFramePending = true;
            firstFrameWatch = sinceLoad;
            FlushFrames();
        }

        public static void Frame(double ms, int vertices)
        {
            if (!Enabled)
            {
                return;
            }
            if (firstFramePending)
            {
                firstFramePending = false;
                Write("viewport.firstframe", frameWhat, ms, "verts=" + vertices + (firstFrameWatch != null ? string.Format(" sinceLoad={0:0.0}", firstFrameWatch.Elapsed.TotalMilliseconds) : ""));
                return;
            }
            if (!frameWindow.IsRunning)
            {
                frameWindow.Restart();
            }
            frames++;
            frameSum += ms;
            frameMax = Math.Max(frameMax, ms);
            if (frameWindow.ElapsedMilliseconds >= 1000)
            {
                Write("viewport.frame", frameWhat, frameSum / frames, string.Format("max={0:0.0} frames={1} verts={2}", frameMax, frames, vertices));
                frames = 0;
                frameSum = 0;
                frameMax = 0;
                frameWindow.Reset();
            }
        }

        private static void FlushFrames()
        {
            frames = 0;
            frameSum = 0;
            frameMax = 0;
            frameWindow.Reset();
        }
    }
}
