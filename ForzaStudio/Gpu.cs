namespace ForzaStudio
{
    using SharpDX.D3DCompiler;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading.Tasks;
    using System.Windows.Forms;
    using D3D = SharpDX.Direct3D11;
    using DXGI = SharpDX.DXGI;

    // The program's one Direct3D 11 device, shared by every viewport, with the shaders and states they use (user 2026-12-16: "gli
    // shader devono essere compilati una volta sola e poi tenuti in memoria"). The shaders are compiled the first time ever and kept
    // in Shaders.cache beside the program; a changed .hlsl is compiled again. Windows' thread only, but for Prepare.
    internal sealed class Gpu
    {
        // File (embedded resource) -> its entry points.
        private static readonly string[,] Sources =
        {
            { "GameView.hlsl", "CarVS,SunVS,CastVS,FullVS,HomeVS,CarPS,CutPS,GlassPS,MirrorPS,CastPS,SceneryPS,SidePS,FilterPS,RoundPS,HomePS,HomeCutPS,ResolvePS,GlowPS,ShowPS" },
            { "EditorView.hlsl", "MeshVS,LineVS,DotVS,PlainPS,MeshPS" },
            { "Cutout.hlsl", "CutoutPS" },
            { "Textures.hlsl", "WordsPS,TexelPS,PlainTexelPS,LogLuvPS" },
        };

        private static readonly object Key = new object();
        private static Dictionary<string, byte[]> compiled;
        private static Gpu current;

        public D3D.Device Device { get; private set; }
        public D3D.DeviceContext Context { get; private set; }
        public bool Dead { get; private set; }

        private readonly Dictionary<string, IDisposable> things = new Dictionary<string, IDisposable>();

        // The device in use; another one when that was lost.
        public static Gpu Current
        {
            get
            {
                if (current != null && (current.Dead || current.Device.DeviceRemovedReason.Failure))
                {
                    Forget();
                }
                if (current == null)
                {
                    current = new Gpu();
                }
                return current;
            }
        }

        // Something failed on it: whoever draws next gets another one. What others hold of it stays valid until they let go.
        public static void Forget()
        {
            if (current != null)
            {
                current.Dead = true;
                current = null;
            }
        }

        // ---- one picture at a time ----
        // A wait on the window's thread (Parallel.For, a task) lets Windows deliver a paint message: a view then drew in the middle
        // of another one's work, or of its own (errors.log 2026-12-17 00:21: the scenery half made), and the failure took the
        // device away from every view. While Work runs nobody else draws: a view that is asked to is painted when it is over.
        [ThreadStatic]
        private static int working;
        [ThreadStatic]
        private static List<Control> waiting;

        public static bool Busy
        {
            get { return working > 0; }
        }

        public static void Work(Action work)
        {
            working++;
            try
            {
                work();
            }
            finally
            {
                if (--working == 0 && waiting != null)
                {
                    List<Control> late = waiting;
                    waiting = null;
                    foreach (Control view in late)
                    {
                        if (!view.IsDisposed)
                        {
                            view.Invalidate();
                        }
                    }
                }
            }
        }

        // True = not now: the view is painted again after the work going on.
        public static bool Postponed(Control view)
        {
            if (!Busy)
            {
                return false;
            }
            waiting = waiting ?? new List<Control>();
            if (!waiting.Contains(view))
            {
                waiting.Add(view);
            }
            return true;
        }

        private Gpu()
        {
            SharpDX.Direct3D.FeatureLevel[] levels = { SharpDX.Direct3D.FeatureLevel.Level_11_0 };
            try
            {
                this.Device = new D3D.Device(SharpDX.Direct3D.DriverType.Hardware, D3D.DeviceCreationFlags.BgraSupport, levels);
            }
            catch (SharpDX.SharpDXException)
            {
                // No Direct3D 11 card: Windows' own software one, slow but right.
                this.Device = new D3D.Device(SharpDX.Direct3D.DriverType.Warp, D3D.DeviceCreationFlags.BgraSupport, levels);
            }
            this.Context = this.Device.ImmediateContext;
        }

        // The graphics card, or "Microsoft Basic Render Driver" for the software one.
        public string CardName
        {
            get
            {
                using (DXGI.Device one = this.Device.QueryInterface<DXGI.Device>())
                using (DXGI.Adapter adapter = one.Adapter)
                {
                    return adapter.Description.Description.TrimEnd('\0');
                }
            }
        }

        // What a window shows its pictures with.
        public DXGI.SwapChain Chain(IntPtr window, int width, int height)
        {
            DXGI.SwapChainDescription description = new DXGI.SwapChainDescription();
            description.BufferCount = 1;
            description.ModeDescription = new DXGI.ModeDescription(width, height, new DXGI.Rational(0, 1), DXGI.Format.R8G8B8A8_UNorm);
            description.IsWindowed = true;
            description.OutputHandle = window;
            description.SampleDescription = new DXGI.SampleDescription(1, 0);
            description.SwapEffect = DXGI.SwapEffect.Discard;
            description.Usage = DXGI.Usage.RenderTargetOutput;
            using (DXGI.Device one = this.Device.QueryInterface<DXGI.Device>())
            using (DXGI.Adapter adapter = one.Adapter)
            using (DXGI.Factory factory = adapter.GetParent<DXGI.Factory>())
            {
                DXGI.SwapChain chain = new DXGI.SwapChain(factory, this.Device, description);
                factory.MakeWindowAssociation(window, DXGI.WindowAssociationFlags.IgnoreAll);
                return chain;
            }
        }

        // Made once, kept as long as the device.
        public T Shared<T>(string name, Func<T> make) where T : class, IDisposable
        {
            IDisposable thing;
            if (!this.things.TryGetValue(name, out thing))
            {
                thing = make();
                this.things[name] = thing;
            }
            return (T) thing;
        }

        public D3D.PixelShader Pixel(string entry)
        {
            return this.Shared(entry, delegate { return new D3D.PixelShader(this.Device, Code(entry)); });
        }

        public D3D.VertexShader VertexOf(string entry)
        {
            return this.Shared(entry, delegate { return new D3D.VertexShader(this.Device, Code(entry)); });
        }

        public D3D.InputLayout Layout(string name, string entry, D3D.InputElement[] elements)
        {
            return this.Shared(name, delegate { return new D3D.InputLayout(this.Device, Code(entry), elements); });
        }

        // ---- the compiled shaders ----

        private static byte[] Code(string entry)
        {
            return CompileAll()[entry];
        }

        // While the window is still being made. An error comes back when the shaders are asked for.
        public static void Prepare()
        {
            if (compiled != null)
            {
                return;
            }
            Task.Factory.StartNew(delegate
            {
                try
                {
                    CompileAll();
                }
                catch (Exception)
                {
                }
            });
        }

        private static Dictionary<string, byte[]> CompileAll()
        {
            lock (Key)
            {
                if (compiled == null)
                {
                    string[] sources = new string[Sources.GetLength(0)];
                    StringBuilder all = new StringBuilder("1");
                    for (int i = 0; i < sources.Length; i++)
                    {
                        using (StreamReader reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(Sources[i, 0])))
                        {
                            sources[i] = reader.ReadToEnd();
                        }
                        all.Append(Sources[i, 1]).Append(sources[i]);
                    }
                    byte[] mark;
                    using (SHA1 sha = SHA1.Create())
                    {
                        mark = sha.ComputeHash(Encoding.UTF8.GetBytes(all.ToString()));
                    }
                    string cache = Path.Combine(Application.StartupPath, "Shaders.cache");
                    Dictionary<string, byte[]> codes = Read(cache, mark);
                    if (codes == null)
                    {
                        codes = Compile(sources);
                        Write(cache, mark, codes);
                    }
                    compiled = codes;
                }
                return compiled;
            }
        }

        private static Dictionary<string, byte[]> Compile(string[] sources)
        {
            List<string> entries = new List<string>();
            List<int> files = new List<int>();
            for (int i = 0; i < sources.Length; i++)
            {
                foreach (string entry in Sources[i, 1].Split(','))
                {
                    entries.Add(entry);
                    files.Add(i);
                }
            }
            byte[][] made = new byte[entries.Count][];
            string[] problems = new string[entries.Count];
            Parallel.For(0, entries.Count, delegate(int i)
            {
                try
                {
                    string profile = entries[i].EndsWith("VS", StringComparison.Ordinal) ? "vs_5_0" : "ps_5_0";
                    using (CompilationResult result = ShaderBytecode.Compile(sources[files[i]], entries[i], profile, ShaderFlags.PackMatrixRowMajor | ShaderFlags.OptimizationLevel3))
                    {
                        made[i] = (result.Bytecode != null) ? result.Bytecode.Data : null;
                        problems[i] = result.Message;
                    }
                }
                catch (SharpDX.CompilationException e)
                {
                    problems[i] = e.Message;
                }
            });
            Dictionary<string, byte[]> codes = new Dictionary<string, byte[]>();
            for (int i = 0; i < entries.Count; i++)
            {
                if (made[i] == null)
                {
                    throw new InvalidOperationException(Sources[files[i], 0] + ", " + entries[i] + ": " + problems[i]);
                }
                codes[entries[i]] = made[i];
            }
            return codes;
        }

        private static Dictionary<string, byte[]> Read(string path, byte[] mark)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }
                using (BinaryReader reader = new BinaryReader(new MemoryStream(File.ReadAllBytes(path))))
                {
                    if (Convert.ToBase64String(reader.ReadBytes(mark.Length)) != Convert.ToBase64String(mark))
                    {
                        return null;
                    }
                    Dictionary<string, byte[]> codes = new Dictionary<string, byte[]>();
                    for (int i = reader.ReadInt32(); i > 0; i--)
                    {
                        string entry = reader.ReadString();
                        int size = reader.ReadInt32();
                        byte[] code = reader.ReadBytes(size);
                        if (code.Length != size)
                        {
                            return null;
                        }
                        codes[entry] = code;
                    }
                    return codes;
                }
            }
            catch (Exception)
            {
                return null;        // half written or not ours: compiled again
            }
        }

        private static void Write(string path, byte[] mark, Dictionary<string, byte[]> codes)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream())
                {
                    BinaryWriter writer = new BinaryWriter(stream);
                    writer.Write(mark);
                    writer.Write(codes.Count);
                    foreach (KeyValuePair<string, byte[]> code in codes)
                    {
                        writer.Write(code.Key);
                        writer.Write(code.Value.Length);
                        writer.Write(code.Value);
                    }
                    writer.Flush();
                    File.WriteAllBytes(path, stream.ToArray());
                }
            }
            catch (Exception)
            {
                // a folder that cannot be written: compiled at every start
            }
        }
    }
}
