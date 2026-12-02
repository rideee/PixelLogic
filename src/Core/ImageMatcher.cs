using System;
using System.Collections.Generic;
using System.Linq;

namespace PixelLogic.Core
{
    public struct MatchResult
    {
        public double Similarity;      // 0..100 %
        public int X, Y;               // top-left corner of the best match inside the captured buffer
    }

    /// <summary>
    /// Compares a captured screen region with a reference image. Three methods:
    ///   pixels    share of pixels whose R, G and B each differ by at most the tolerance
    ///   rmse      100 * (1 - sqrt(mean squared channel error) / 255)
    ///   template  normalized cross-correlation of luminance (ZNCC), searched over the whole capture,
    ///             first on a reduced copy and then refined at full resolution
    /// </summary>
    public static class ImageMatcher
    {
        public static double Pixels(PixelBuffer a, PixelBuffer b, int tolerance)
        {
            int n = a.Width * a.Height, ok = 0;
            if (n == 0 || a.Width != b.Width || a.Height != b.Height) return 0;
            int[] p = a.Data, q = b.Data;
            for (int i = 0; i < n; i++)
            {
                int c = p[i], d = q[i];
                if (Math.Abs((c & 255) - (d & 255)) <= tolerance &&
                    Math.Abs(((c >> 8) & 255) - ((d >> 8) & 255)) <= tolerance &&
                    Math.Abs(((c >> 16) & 255) - ((d >> 16) & 255)) <= tolerance) ok++;
            }
            return 100.0 * ok / n;
        }

        public static double Rmse(PixelBuffer a, PixelBuffer b)
        {
            int n = a.Width * a.Height;
            if (n == 0 || a.Width != b.Width || a.Height != b.Height) return 0;
            long sum = 0;
            for (int i = 0; i < n; i++)
            {
                int c = a.Data[i], d = b.Data[i];
                int x = (c & 255) - (d & 255), y = ((c >> 8) & 255) - ((d >> 8) & 255), z = ((c >> 16) & 255) - ((d >> 16) & 255);
                sum += x * x + y * y + z * z;
            }
            return 100.0 * (1 - Math.Sqrt(sum / (3.0 * n)) / 255);
        }

        class Gray
        {
            public int W, H;
            public float[] D;
        }

        /// <summary>Averages step x step pixels into one luminance value.</summary>
        static Gray ToGray(PixelBuffer b, int step)
        {
            var g = new Gray { W = b.Width / step, H = b.Height / step };
            g.D = new float[g.W * g.H];
            for (int y = 0; y < g.H; y++)
                for (int x = 0; x < g.W; x++)
                {
                    int sum = 0;
                    for (int j = 0; j < step; j++)
                        for (int i = 0; i < step; i++)
                        {
                            int c = b.Data[(y * step + j) * b.Width + x * step + i];
                            sum += ((c >> 16) & 255) * 299 + ((c >> 8) & 255) * 587 + (c & 255) * 114;
                        }
                    g.D[y * g.W + x] = sum / (1000f * step * step);
                }
            return g;
        }

        /// <summary>Zero-mean normalized cross-correlation at one offset, 0..1. Flat images fall back to their brightness difference.</summary>
        static double Ncc(Gray s, Gray t, int ox, int oy, double meanT, double devT)
        {
            int n = t.W * t.H;
            double sum = 0, sumSq = 0, cross = 0;
            for (int y = 0; y < t.H; y++)
            {
                int si = (oy + y) * s.W + ox, ti = y * t.W;
                for (int x = 0; x < t.W; x++)
                {
                    double v = s.D[si + x];
                    sum += v;
                    sumSq += v * v;
                    cross += v * t.D[ti + x];
                }
            }
            double mean = sum / n;
            double devS = Math.Sqrt(Math.Max(0, sumSq / n - mean * mean));
            const double Flat = 1.0;
            if (devT < Flat && devS < Flat) return 1 - Math.Abs(mean - meanT) / 255;
            if (devT < Flat || devS < Flat) return 0;
            return Math.Max(0, Math.Min(1, (cross / n - mean * meanT) / (devS * devT)));
        }

        static void Stats(Gray g, out double mean, out double dev)
        {
            double sum = 0, sq = 0;
            foreach (float v in g.D) { sum += v; sq += (double)v * v; }
            mean = sum / g.D.Length;
            dev = Math.Sqrt(Math.Max(0, sq / g.D.Length - mean * mean));
        }

        public static MatchResult Template(PixelBuffer screen, PixelBuffer template)
        {
            var best = new MatchResult();
            if (template.Width == 0 || template.Height == 0 || template.Width > screen.Width || template.Height > screen.Height) return best;

            Gray s = ToGray(screen, 1), t = ToGray(template, 1);
            double meanT, devT;
            Stats(t, out meanT, out devT);

            int rangeX = s.W - t.W, rangeY = s.H - t.H;
            int smaller = Math.Min(t.W, t.H);
            int step = smaller >= 32 ? 4 : smaller >= 12 ? 2 : 1;
            if ((rangeX + 1) * (rangeY + 1) <= 64) step = 1;

            var candidates = new List<MatchResult>();
            if (step == 1) candidates.Add(new MatchResult());
            else
            {
                // coarse pass; a template offset that is not a multiple of "step" still correlates well enough to be a candidate
                Gray cs = ToGray(screen, step), ct = ToGray(template, step);
                double cm, cd;
                Stats(ct, out cm, out cd);
                for (int y = 0; y <= cs.H - ct.H; y++)
                    for (int x = 0; x <= cs.W - ct.W; x++)
                        candidates.Add(new MatchResult { Similarity = Ncc(cs, ct, x, y, cm, cd), X = x * step, Y = y * step });
                candidates = candidates.OrderByDescending(c => c.Similarity).Take(12).ToList();
            }

            best.Similarity = -1;
            var seen = new HashSet<long>();
            foreach (MatchResult c in candidates)
            {
                int x0 = step == 1 ? 0 : Math.Max(0, c.X - step), x1 = step == 1 ? rangeX : Math.Min(rangeX, c.X + step);
                int y0 = step == 1 ? 0 : Math.Max(0, c.Y - step), y1 = step == 1 ? rangeY : Math.Min(rangeY, c.Y + step);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        if (step > 1 && !seen.Add((long)y << 32 | (uint)x)) continue;
                        double v = Ncc(s, t, x, y, meanT, devT);
                        if (v > best.Similarity) best = new MatchResult { Similarity = v, X = x, Y = y };
                    }
            }
            best.Similarity = Math.Max(0, best.Similarity) * 100;
            return best;
        }
    }

    /// <summary>Evaluates image conditions. Used by both the engine and the live preview so they always agree.</summary>
    public class ImageProbe
    {
        public class Result
        {
            public double Similarity;
            public bool Match;                 // before negation
            public string Error;
            public RectI Found;                // where the (best) match is on the screen
            public PixelBuffer Captured;
        }

        readonly IScreen screen;
        readonly PixelBuffer buffer = new PixelBuffer();
        string decodedFrom;
        PixelBuffer reference;

        public ImageProbe(IScreen screen) { this.screen = screen; }

        public Result Check(Condition c, Func<string, double> number)
        {
            var region = new RectI((int)number(c.Get("x")), (int)number(c.Get("y")), (int)number(c.Get("w")), (int)number(c.Get("h")));
            var r = new Result { Found = region, Captured = buffer };
            string image = c.Get("image");
            if (image == "" || region.W <= 0 || region.H <= 0) { r.Error = L.T("No screen region selected yet."); return r; }
            if (region.W > 20000 || region.H > 20000) { r.Error = L.T("The region is too large."); return r; }
            if (!ReferenceEquals(decodedFrom, image) && decodedFrom != image)
            {
                reference = screen.DecodeImage(image);
                decodedFrom = image;
            }
            if (reference == null) { r.Error = L.T("The reference image is damaged. Select the region again."); return r; }

            string algorithm = c.Get("algorithm");
            if (algorithm == "template")
            {
                int margin = (int)Math.Max(0, Math.Min(5000, number(c.Get("margin"))));
                RectI v = screen.VirtualBounds;
                int x0 = Math.Max(v.X, region.X - margin), y0 = Math.Max(v.Y, region.Y - margin);
                int x1 = Math.Min(v.X + v.W, region.X + region.W + margin), y1 = Math.Min(v.Y + v.H, region.Y + region.H + margin);
                if (x1 - x0 < reference.Width || y1 - y0 < reference.Height) { r.Error = L.T("The search area is smaller than the reference image."); return r; }
                screen.Capture(new RectI(x0, y0, x1 - x0, y1 - y0), buffer);
                MatchResult m = ImageMatcher.Template(buffer, reference);
                r.Similarity = m.Similarity;
                r.Found = new RectI(x0 + m.X, y0 + m.Y, reference.Width, reference.Height);
            }
            else
            {
                if (reference.Width != region.W || reference.Height != region.H)
                {
                    r.Error = L.T("The region size differs from the reference image. Use Recapture.");
                    return r;
                }
                screen.Capture(region, buffer);
                r.Similarity = algorithm == "rmse"
                    ? ImageMatcher.Rmse(buffer, reference)
                    : ImageMatcher.Pixels(buffer, reference, (int)number(c.Get("tolerance")));
            }
            r.Match = r.Similarity + 1e-9 >= MinSimilarity(c, number);
            return r;
        }

        public static double MinSimilarity(Condition c, Func<string, double> number)
        {
            double v = number(c.Get("threshold"));
            return c.Get("measure") == "diff" ? 100 - v : v;
        }
    }
}
