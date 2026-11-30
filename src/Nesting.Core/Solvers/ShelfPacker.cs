using System;
using System.Collections.Generic;

namespace Nesting.Core.Solvers
{
    /// <summary>
    /// 层式（货架）装箱：把零件按「一层一层」摆，每层高度取该层最高件，
    /// 层内从左往右紧密排列，层满就往上换一层，层用完就换一张板。
    ///
    /// 为什么需要它：MaxRects 自由矩形装箱在"件与件尺寸差得远"时最紧，
    /// 但遇到一批**高度几乎相同**的板件（比如 703~821 这么一档），自由矩形会
    /// 因为每件宽度不同而裂出一堆窄缝，这些缝一件都放不进去；
    /// 而人工排版的做法就是分层 —— 每层高度取该层最高的那件，层内按宽度拼满，
    /// 一层 1210 宽能用掉 1150~1190，三层正好填满一张板。
    ///
    /// 本算法只做"分层 + 层内一维装箱"，不旋转（朝向由 RotationPolicy 决定，
    /// 但这里保持原朝向；需要旋转的场景交给 MaxRects 那条路）。
    /// </summary>
    public static class ShelfPacker
    {
        /// <summary>层内一维装箱用的排序</summary>
        public enum LayerFill
        {
            /// <summary>宽度降序：先放大件，层内尽量少留缝</summary>
            WidthDesc,
            /// <summary>面积降序：综合考虑宽高，长条件优先</summary>
            AreaDesc,
            /// <summary>宽度升序：小件先填，缝更细但可能把大件挤到下一层</summary>
            WidthAsc
        }

        /// <summary>
        /// 层选择的口径。
        ///
        /// 这里有个反直觉的地方：**只看"层宽用得最满"是不够的**。
        /// 每层都取最满的组合，会把宽件早早用掉，剩下的窄件堆到后面几层，
        /// 那几层就填不满了。实测这批 29 件：只按最满选是 4 张，
        /// 加上"层高尽量矮"的权重才排到 3 张。
        /// </summary>
        public enum LayerPick
        {
            /// <summary>层宽用得最满（最贴近人工排版的行为）</summary>
            FullestWidth,
            /// <summary>层内零件面积 / (层高 × 板宽) 最大，兼顾"层别太高"</summary>
            Density,
            /// <summary>
            /// 层宽填充率 − 层高惩罚：在"够满"的前提下属意矮层，
            /// 矮层省下来的高度留给后面的层，全局更容易排满。
            /// </summary>
            Balanced
        }

        public sealed class Options
        {
            public double Spacing;
            public double Margin;
            public LayerPick Pick = LayerPick.FullestWidth;
            public LayerFill Fill = LayerFill.WidthDesc;
        }

        private sealed class Layer
        {
            public double Height;
            public double UsedWidth;
            public double UsedArea;
            public List<PackItem> Items = new List<PackItem>();
        }

        /// <summary>
        /// 把 items 装进 bins；有任何一件在所有规格里都放不下则返回 null。
        /// </summary>
        public static List<PackBin> Pack(List<PackItem> items, List<SheetSpec> specs,
                                         Options opt)
        {
            if (items == null || items.Count == 0) return new List<PackBin>();
            if (specs == null || specs.Count == 0) return null;

            double spacing = Math.Max(0, opt.Spacing);
            double margin = Math.Max(0, opt.Margin);

            // 每次尝试独立副本：后面会改写 Px/Py，共用对象会污染其他尝试
            var remaining = new List<PackItem>(items.Count);
            foreach (PackItem it in items) remaining.Add(Fixed(it));

            var bins = new List<PackBin>();

            while (remaining.Count > 0)
            {
                SheetSpec spec = ChooseSheet(remaining, specs, margin);
                if (spec == null) return null;

                var bin = new PackBin(spec.Width, spec.Height, spec.Name, margin);
                double usableW = spec.Width - 2 * margin;
                double usableH = spec.Height - 2 * margin;

                // 兜底：这张板按当前朝向一件都放不下（例如只有转过来才够的件）。
                // 没有这一步会死循环 —— 层永远选不出来，remaining 一件不掉，
                // 又开一张同样的板，再来一次。
                bool anyFit = false;
                foreach (PackItem it in remaining)
                {
                    if (it.W0 <= usableW + 1e-9 && it.H0 <= usableH + 1e-9) { anyFit = true; break; }
                }
                if (!anyFit) return null;

                double y = 0;

                while (remaining.Count > 0)
                {
                    double availH = usableH - y;
                    if (availH <= 1e-9) break;

                    Layer layer = ChooseLayer(remaining, usableW, availH, spacing, opt);
                    if (layer == null) break;

                    double x = 0;
                    for (int i = 0; i < layer.Items.Count; i++)
                    {
                        PackItem it = layer.Items[i];
                        it.Px = margin + x;
                        it.Py = margin + y;
                        it.Rotated = false;
                        it.W = it.W0;
                        it.H = it.H0;

                        bin.Items.Add(it);
                        bin.UsedArea += it.Part.NetArea;
                        x += it.W0 + (i + 1 < layer.Items.Count ? spacing : 0);

                        remaining.Remove(it);
                    }

                    y += layer.Height + spacing;
                }

                // 这张板上什么都没放下：规格选错了（尺寸够但形状不合），换一张也没用
                if (bin.Items.Count == 0) return null;
                bins.Add(bin);
            }

            return bins;
        }

        /// <summary>选一张"当前剩余件里最难装的那件"刚好需要的板</summary>
        private static SheetSpec ChooseSheet(List<PackItem> remaining, List<SheetSpec> specs,
                                             double margin)
        {
            SheetSpec pick = null;
            double bestArea = -1;

            foreach (PackItem it in remaining)
            {
                SheetSpec s = MinSpec(it, specs, margin);
                if (s == null) return null;   // 这件任何板都装不下

                double a = s.Width * s.Height;
                if (a > bestArea) { bestArea = a; pick = s; }
            }
            return pick;
        }

        private static SheetSpec MinSpec(PackItem it, List<SheetSpec> specs, double margin)
        {
            foreach (SheetSpec s in specs)
            {
                double uw = s.Width - 2 * margin, uh = s.Height - 2 * margin;
                if (it.W0 <= uw + 1e-9 && it.H0 <= uh + 1e-9) return s;

                // 允许旋转的件也算"装得下"：层式这边不主动转，但选板不能把它漏掉
                if (it.CanRotate && it.H0 <= uw + 1e-9 && it.W0 <= uh + 1e-9) return s;
            }
            return null;
        }

        /// <summary>
        /// 在当前剩余件里挑一层：枚举"层高"（取剩余件的各种高度），
        /// 每个层高做一次层内一维装箱，按评分取最好的一层。
        ///
        /// 枚举层高是这步的关键：层高不该由"排在最前面那件"决定，
        /// 而应该由"哪一档高度能让这层装得最满"决定。人工排版那些层高
        /// 821/761/723 就是这么来的。
        /// </summary>
        private static Layer ChooseLayer(List<PackItem> remaining, double usableW,
                                         double availH, double spacing, Options opt)
        {
            // 候选层高：剩余件里所有不超过剩余高度的不同高度
            var heights = new List<double>();
            foreach (PackItem it in remaining)
            {
                if (it.H0 > availH + 1e-9) continue;
                bool seen = false;
                foreach (double h in heights)
                    if (Math.Abs(h - it.H0) < 1e-9) { seen = true; break; }
                if (!seen) heights.Add(it.H0);
            }
            if (heights.Count == 0) return null;
            heights.Sort((a, b) => b.CompareTo(a));

            Layer best = null;
            double bestScore = double.MinValue;

            foreach (double h in heights)
            {
                Layer cand = FillLayer(remaining, h, usableW, spacing, opt);
                if (cand == null) continue;

                double fillRate = cand.UsedWidth / usableW;
                double score;
                switch (opt.Pick)
                {
                    case LayerPick.Density:
                        score = cand.UsedArea / (h * usableW);
                        break;
                    case LayerPick.Balanced:
                        // 填得满优先，但层高每多用掉一成板高，扣 0.35 分：
                        // 高度是全局资源，一层用掉 821 就少装一层矮的
                        score = fillRate - (h / Math.Max(1e-9, availH)) * 0.35;
                        break;
                    default:
                        score = fillRate;
                        break;
                }

                // 同分时取层高更小的：矮层给上面留的空间多，后面更好安排
                if (score > bestScore + 1e-9 ||
                    (Math.Abs(score - bestScore) <= 1e-9 && best != null && h < best.Height))
                {
                    bestScore = score;
                    best = cand;
                }
            }

            return best;
        }

        /// <summary>
        /// 把不超过层高 h 的件装进一层。
        ///
        /// 层内是**一维装箱**，不是"按宽度排下去能放就放"：
        /// 后者先塞两件 562 宽的，占掉 1128，剩下的 82mm 一件都放不进去；
        /// 而 333.6+243.6+296.4+296.4 = 1170、562.6+333.6+296.4 = 1192.6
        /// 这类组合才是人工排版真正的做法。所以件数不多时用分支限界
        /// 直接搜"总宽最接近板宽的子集"，件数太多才退回贪心。
        /// </summary>
        private static Layer FillLayer(List<PackItem> remaining, double h, double usableW,
                                       double spacing, Options opt)
        {
            var pool = new List<PackItem>();
            foreach (PackItem it in remaining)
                if (it.H0 <= h + 1e-9) pool.Add(it);

            if (pool.Count == 0) return null;

            List<PackItem> chosen = pool.Count <= DfsPoolLimit
                ? BestSubset(pool, usableW, spacing)
                : GreedyFill(pool, usableW, spacing, opt.Fill);

            if (chosen == null || chosen.Count == 0) return null;

            var layer = new Layer { Height = h };
            double w = 0;
            for (int i = 0; i < chosen.Count; i++)
            {
                layer.Items.Add(chosen[i]);
                w += chosen[i].W0 + (i > 0 ? spacing : 0);
                layer.UsedArea += chosen[i].W0 * chosen[i].H0;
            }
            layer.UsedWidth = w;
            return layer;
        }

        /// <summary>层内件数超过这个数就不做精确搜索（29 件级的料板够用即可）</summary>
        private const int DfsPoolLimit = 80;

        /// <summary>单次子集搜索的节点上限，防止件数多时卡住（超了就用当前最优）</summary>
        private const int DfsNodeLimit = 40000;

        /// <summary>
        /// 在 pool 里挑一个"占宽不超过容量、总宽最大"的子集（0/1 装箱的子集和）。
        ///
        /// 用分支限界而不是动态规划：一层的件通常只有 3~6 件，
        /// 按宽度降序排好再拿"剩下的全取也超不过当前最优"剪枝，几十个节点就收敛；
        /// 宽度是 0.1mm 精度的小数，DP 要先量化，反而更啰嗦。
        /// </summary>
        private static List<PackItem> BestSubset(List<PackItem> pool, double capacity,
                                                 double spacing)
        {
            var items = new List<PackItem>(pool);
            items.Sort((a, b) => a.W0 != b.W0 ? b.W0.CompareTo(a.W0) : a.Seq.CompareTo(b.Seq));

            // 剩余件"全取"能占多少宽，用于剪枝
            var suffix = new double[items.Count + 1];
            for (int i = items.Count - 1; i >= 0; i--)
                suffix[i] = suffix[i + 1] + items[i].W0 + spacing;

            double limit = capacity + spacing;   // n 件占 n*(w+spacing)，再减掉末尾那一份

            var picked = new List<PackItem>();
            var best = new List<PackItem>();
            double bestSum = 0;
            int nodes = 0;

            void Dfs(int i, double remain, double sum)
            {
                if (sum > bestSum + 1e-9)
                {
                    bestSum = sum;
                    best = new List<PackItem>(picked);
                }
                if (i >= items.Count) return;
                if (sum + suffix[i] <= bestSum + 1e-9) return;
                if (++nodes > DfsNodeLimit) return;

                PackItem it = items[i];
                double need = it.W0 + spacing;
                if (need <= remain + 1e-9)
                {
                    picked.Add(it);
                    Dfs(i + 1, remain - need, sum + need);
                    picked.RemoveAt(picked.Count - 1);
                }
                Dfs(i + 1, remain, sum);
            }

            Dfs(0, limit, 0);
            return best;
        }

        /// <summary>件数太多时的退路：按顺序首次适配，不做精确搜索</summary>
        private static List<PackItem> GreedyFill(List<PackItem> pool, double capacity,
                                                 double spacing, LayerFill fill)
        {
            var list = new List<PackItem>(pool);
            switch (fill)
            {
                case LayerFill.WidthAsc:
                    list.Sort((a, b) => a.W0 != b.W0 ? a.W0.CompareTo(b.W0) : a.Seq.CompareTo(b.Seq));
                    break;
                case LayerFill.AreaDesc:
                    list.Sort((a, b) =>
                    {
                        double aa = a.W0 * a.H0, bb = b.W0 * b.H0;
                        if (Math.Abs(aa - bb) > 1e-6) return bb.CompareTo(aa);
                        return a.Seq.CompareTo(b.Seq);
                    });
                    break;
                default:
                    list.Sort((a, b) => a.W0 != b.W0 ? b.W0.CompareTo(a.W0) : a.Seq.CompareTo(b.Seq));
                    break;
            }

            var res = new List<PackItem>();
            double x = 0;
            foreach (PackItem it in list)
            {
                double need = it.W0 + (res.Count > 0 ? spacing : 0);
                if (x + need > capacity + 1e-9) continue;
                res.Add(it);
                x += need;
            }
            return res;
        }

        /// <summary>复制一件并锁死朝向（层式排样不改变朝向）</summary>
        private static PackItem Fixed(PackItem it)
        {
            return new PackItem
            {
                Seq = it.Seq,
                Part = it.Part,
                InstanceIndex = it.InstanceIndex,
                W0 = it.W0,
                H0 = it.H0,
                W = it.W0,
                H = it.H0,
                CanRotate = it.CanRotate,
                RequiredSpec = it.RequiredSpec
            };
        }
    }
}
