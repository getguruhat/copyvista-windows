using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace CopyVista
{
    /// <summary>
    /// "Cut out": removes the background around the main subject with the u2netp salient-object model (Apache-2.0, 4.6 MB, embedded in the exe).
    /// The model runs through Windows ML, which is part of Windows 10 1809+ and Windows 11, so no extra DLLs ship with the app.
    /// </summary>
    public static class Cutout
    {
        const int Size = 320;
        static readonly float[] Mean = { 0.485f, 0.456f, 0.406f }, Std = { 0.229f, 0.224f, 0.225f };
        static readonly object Gate = new object();
        static string dir;

        static string Extract(string resource)
        {
            lock (Gate)
            {
                if (dir == null) { dir = StorePackage.SharedDir("models", Path.Combine(Prefs.DataDir, "models")); }
                var path = Path.Combine(dir, resource);
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
                {
                    if (s == null) throw new Exception("Missing embedded " + resource);
                    if (!File.Exists(path) || new FileInfo(path).Length != s.Length)
                        using (var f = File.Create(path)) s.CopyTo(f);
                }
                return path;
            }
        }

        /// <summary>The crop with its background made transparent, or null when no clear subject was found.</summary>
        public static async Task<Bitmap> Remove(Bitmap crop)
        {
            var model = Extract("u2netp.onnx"); var script = Extract("onnx.ps1");
            var inFile = Ocr.TempFile("bin"); var outFile = Ocr.TempFile("bin");
            try
            {
                File.WriteAllBytes(inFile, Preprocess(crop));
                await Proc.PowerShell(script, "-Model \"" + model + "\" -In \"" + inFile + "\" -Out \"" + outFile + "\" -Shape 1,3," + Size + "," + Size, 90000);
                if (!File.Exists(outFile)) throw new Exception("The model produced no output.");
                return Apply(crop, File.ReadAllBytes(outFile));
            }
            finally { try { File.Delete(inFile); } catch { } try { File.Delete(outFile); } catch { } }
        }

        /// <summary>320x320 RGB, scaled by the brightest value, normalised with the ImageNet mean and deviation, as planar floats (NCHW).</summary>
        static byte[] Preprocess(Bitmap src)
        {
            using (var small = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.Clear(Color.White); g.DrawImage(src, 0, 0, Size, Size); }
                var data = small.LockBits(new Rectangle(0, 0, Size, Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var px = new byte[Size * Size * 4];
                Marshal.Copy(data.Scan0, px, 0, px.Length); small.UnlockBits(data);
                float max = 1;
                for (int i = 0; i < px.Length; i += 4) { max = Math.Max(max, Math.Max(px[i], Math.Max(px[i + 1], px[i + 2]))); }
                var f = new float[3 * Size * Size]; int plane = Size * Size;
                for (int p = 0; p < plane; p++)
                {
                    int i = p * 4; // BGRA
                    f[p] = (px[i + 2] / max - Mean[0]) / Std[0];
                    f[plane + p] = (px[i + 1] / max - Mean[1]) / Std[1];
                    f[2 * plane + p] = (px[i] / max - Mean[2]) / Std[2];
                }
                var bytes = new byte[f.Length * 4]; Buffer.BlockCopy(f, 0, bytes, 0, bytes.Length);
                return bytes;
            }
        }

        /// <summary>Turns the 320x320 mask into the alpha channel of a copy of the crop. Null when the mask is nearly empty or nearly everything.</summary>
        static Bitmap Apply(Bitmap crop, byte[] raw)
        {
            int n = Size * Size; if (raw.Length < n * 4) throw new Exception("Unexpected model output size " + raw.Length);
            var m = new float[n]; Buffer.BlockCopy(raw, 0, m, 0, n * 4);
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var v in m) { if (v < lo) lo = v; if (v > hi) hi = v; }
            if (hi - lo < 1e-6f) return null;
            int covered = 0;
            using (var mask = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            {
                var md = mask.LockBits(new Rectangle(0, 0, Size, Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                var mp = new byte[n * 4];
                for (int i = 0; i < n; i++)
                {
                    float v = (m[i] - lo) / (hi - lo); if (v > 0.5f) covered++;
                    byte b = (byte)Math.Round(Math.Max(0, Math.Min(1, v)) * 255);
                    mp[i * 4] = mp[i * 4 + 1] = mp[i * 4 + 2] = b; mp[i * 4 + 3] = 255;
                }
                Marshal.Copy(mp, 0, md.Scan0, mp.Length); mask.UnlockBits(md);
                double share = (double)covered / n;
                if (share < 0.02 || share > 0.98) return null;

                int w = crop.Width, h = crop.Height;
                using (var big = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(big)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(mask, new Rectangle(0, 0, w, h), 0, 0, Size, Size, GraphicsUnit.Pixel); }
                    var res = Gfx.Copy32(crop);
                    var rd = res.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                    var bd = big.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    var rp = new byte[Math.Abs(rd.Stride) * h]; var bp = new byte[Math.Abs(bd.Stride) * h];
                    Marshal.Copy(rd.Scan0, rp, 0, rp.Length); Marshal.Copy(bd.Scan0, bp, 0, bp.Length);
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            float a = bp[y * bd.Stride + x * 4] / 255f;
                            a = a < 0.06f ? 0 : a > 0.94f ? 1 : (a - 0.06f) / 0.88f; // a little contrast so the edge isn't a halo
                            rp[y * rd.Stride + x * 4 + 3] = (byte)Math.Round(a * 255);
                        }
                    Marshal.Copy(rp, 0, rd.Scan0, rp.Length); res.UnlockBits(rd); big.UnlockBits(bd);
                    return res;
                }
            }
        }
    }
}
