using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Nesting.AutoCAD.UI;
using Nesting.Core;
using Nesting.Core.Solvers;

namespace SmokeTest
{
    /// <summary>
    /// 不依赖 AutoCAD 的冒烟测试：验证几何离散、品种归并、JSON 协议三块。
    /// 运行：dotnet run --project tests/SmokeTest
    /// </summary>
    internal static class Program
    {
        private static int _failed;

        private static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            if (args != null && args.Length > 0 && args[0] == "debug")
            {
                DebugNest.Run();
                return 0;
            }

            Console.WriteLine("===== CAD 排样 Core 冒烟测试 =====\n");

            TestBulgeSemicircle();
            TestBulgeQuarter();
            TestBulgeNegative();
            TestBulgeStraight();
            TestGrouping();
            TestJsonRoundTrip();
            TestNestRealJob();
            TestNestStress();
            TestSpecSelection();
            TestSheetPreferLarge();
            TestPlanCompare();
            TestMargin();
            TestKeywordRotation();
            TestTextHandles();
            TestFreeArea();
            TestLastSheetStrip();
            TestShelfPacking();
            TestPanelSettings();
            TestInsertOrigin();
            TestPlacementRotation();

            Console.WriteLine();
            if (_failed == 0)
            {
                Console.WriteLine("全部通过。");
                return 0;
            }
            Console.WriteLine("失败 " + _failed + " 项。");
            return 1;
        }

        // ------------------------------------------------------------------
        // 凸度圆弧：验证采样点确实落在同一个圆上
        // ------------------------------------------------------------------
        private static void TestBulgeSemicircle()
        {
            var p1 = new Vec2(0, 0);
            var p2 = new Vec2(100, 0);
            var pts = new List<Vec2> { p1 };

            // bulge = 1 → 圆心角 180°，半径应为弦长一半
            GeometryUtil.AppendBulgeArc(pts, p1, p2, 1.0, 0.1);

            double maxErr = 0, maxSagitta = 0;
            double minY = 0, maxY = 0;
            var center = new Vec2(50, 0);
            for (int i = 0; i < pts.Count; i++)
            {
                maxErr = Math.Max(maxErr, Math.Abs(pts[i].DistanceTo(center) - 50.0));
                minY = Math.Min(minY, pts[i].Y);
                maxY = Math.Max(maxY, pts[i].Y);

                if (i > 0)
                {
                    var mid = new Vec2((pts[i].X + pts[i - 1].X) / 2, (pts[i].Y + pts[i - 1].Y) / 2);
                    maxSagitta = Math.Max(maxSagitta, 50.0 - mid.DistanceTo(center));
                }
            }

            Check("半圆 bulge=1 采样点落在半径 50 的圆上", maxErr < 0.01, "最大偏差 " + maxErr.ToString("F6") + " mm");
            Check("半圆弦高误差 <= 容差 0.1mm", maxSagitta <= 0.1001, "最大弦高 " + maxSagitta.ToString("F4") + " mm");
            Check("半圆分段数经济（<= 40 段）", pts.Count - 1 <= 40, (pts.Count - 1) + " 段");
            Check("半圆端点落在 (100,0)", pts[pts.Count - 1].DistanceTo(p2) < 1e-9, "");

            Console.WriteLine("    圆弧朝向：y 范围 [" + minY.ToString("F2") + ", " + maxY.ToString("F2") +
                              "]（正 bulge 为逆时针，AutoCAD 定义下应偏 x 轴负侧）");
        }

        private static void TestBulgeQuarter()
        {
            var p1 = new Vec2(0, 0);
            var p2 = new Vec2(100, 0);
            var pts = new List<Vec2> { p1 };

            // bulge = tan(22.5°) → 圆心角 90°
            double bulge = Math.Tan(Math.PI / 8.0);
            GeometryUtil.AppendBulgeArc(pts, p1, p2, bulge, 0.05);

            // 90° 圆心角、弦长 100 → 半径 = 100 / (2·sin45°)
            double r = 100.0 / (2.0 * Math.Sin(Math.PI / 4.0));
            double maxErr = 0;
            foreach (Vec2 p in pts)
                maxErr = Math.Max(maxErr, DistanceToChordCircle(p, p1, p2, r));
            Check("四分之一圆 bulge=tan22.5° 半径一致", maxErr < 0.05, "最大偏差 " + maxErr.ToString("F6") + "mm, r=" + r.ToString("F3"));
        }

        /// <summary>点到「过 p1/p2 且半径 r 的圆」圆心的距离偏差</summary>
        private static double DistanceToChordCircle(Vec2 p, Vec2 p1, Vec2 p2, double r)
        {
            // 圆心在弦的垂直平分线上，距弦中点 h = sqrt(r^2 - (L/2)^2)
            double L = p1.DistanceTo(p2);
            double h = Math.Sqrt(Math.Max(0, r * r - L * L / 4.0));
            var mid = new Vec2((p1.X + p2.X) / 2, (p1.Y + p2.Y) / 2);
            var n = new Vec2(-(p2.Y - p1.Y) / L, (p2.X - p1.X) / L);
            var c1 = new Vec2(mid.X + n.X * h, mid.Y + n.Y * h);
            var c2 = new Vec2(mid.X - n.X * h, mid.Y - n.Y * h);
            return Math.Min(Math.Abs(p.DistanceTo(c1) - r), Math.Abs(p.DistanceTo(c2) - r));
        }

        private static void TestBulgeNegative()
        {
            var p1 = new Vec2(0, 0);
            var p2 = new Vec2(100, 0);
            var pos = new List<Vec2> { p1 };
            var neg = new List<Vec2> { p1 };

            GeometryUtil.AppendBulgeArc(pos, p1, p2, 1.0, 0.1);
            GeometryUtil.AppendBulgeArc(neg, p1, p2, -1.0, 0.1);

            // 正负 bulge 应在弦的两侧
            double posMinY = 0, negMaxY = 0;
            for (int i = 0; i < pos.Count; i++) posMinY = Math.Min(posMinY, pos[i].Y);
            for (int i = 0; i < neg.Count; i++) negMaxY = Math.Max(negMaxY, neg[i].Y);

            bool opposite = (posMinY < -1 && negMaxY > 1) || (posMinY > 1 && negMaxY < -1);
            Check("正负 bulge 分居弦两侧", opposite,
                  "bulge=+1 最低 y=" + posMinY.ToString("F2") + "，bulge=-1 最高 y=" + negMaxY.ToString("F2"));
        }

        private static void TestBulgeStraight()
        {
            var pts = new List<Vec2> { new Vec2(0, 0) };
            GeometryUtil.AppendBulgeArc(pts, new Vec2(0, 0), new Vec2(100, 0), 0.0, 0.1);
            Check("bulge=0 只产生终点", pts.Count == 2, pts.Count + " 点");
        }

        // ------------------------------------------------------------------
        // 品种归并
        // ------------------------------------------------------------------
        private static void TestGrouping()
        {
            var raws = new List<RawPart>();

            // 矩形 400x200，4 个实例放在不同位置
            for (int i = 0; i < 4; i++)
                raws.Add(new RawPart
                {
                    BlockName = "PL-400X200",
                    Handle = "R" + i,
                    Outer = Rect(i * 1000 + 10, i * 500 + 20, 400, 200)
                });

            // L 形 2 个实例
            for (int i = 0; i < 2; i++)
                raws.Add(new RawPart
                {
                    BlockName = "L-BRACKET",
                    Handle = "L" + i,
                    Outer = LShape(3000 + i * 800, 4000)
                });

            // 同一个矩形但以 90° 插入（宽高互换）
            raws.Add(new RawPart
            {
                BlockName = "PL-400X200",
                Handle = "R90",
                Outer = Rect(6000, 6000, 200, 400)
            });

            List<string> warnings;
            List<PartType> types = PartGrouper.Group(raws, out warnings);

            Check("7 个块归并为 3 个品种（矩形/L形/旋转矩形）", types.Count == 3,
                  "实际 " + types.Count + " 个");

            int rectQty = 0, lQty = 0;
            foreach (PartType t in types)
            {
                if (t.BlockName == "PL-400X200" && t.Width > t.Height) rectQty = t.Quantity;
                if (t.BlockName == "L-BRACKET") lQty = t.Quantity;
                Console.WriteLine(string.Format("    {0,-5} {1,-12} {2,7:0.#}x{3,-7:0.#} 数量 {4}  净面积 {5:N0}",
                    t.Id, t.BlockName, t.Width, t.Height, t.Quantity, t.NetArea));
            }

            Check("同位置无关的矩形实例归并为 4 件", rectQty == 4, "实际 " + rectQty + " 件");
            Check("L 形归并为 2 件", lQty == 2, "实际 " + lQty + " 件");
        }

        // ------------------------------------------------------------------
        // JSON 协议
        // ------------------------------------------------------------------
        private static void TestJsonRoundTrip()
        {
            var job = new NestJob { BatchId = "TEST", Unit = "mm" };
            job.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            job.Parts.Add(new PartType
            {
                Id = "P001",
                BlockName = "侧板",
                Outer = Rect(0, 0, 400, 200),
                NetArea = 80000,
                Width = 400,
                Height = 200,
                Quantity = 3,
                Handles = new List<string> { "A1", "A2", "A3" }
            });

            var opts = new JsonSerializerOptions
            {
                IncludeFields = true,
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };

            string json = JsonSerializer.Serialize(job, opts);
            NestJob back = JsonSerializer.Deserialize<NestJob>(json, opts);

            Check("JSON 往返后板材数一致", back.Sheets.Count == 1, "");
            Check("JSON 往返后零件数一致", back.Parts.Count == 1, "");
            Check("JSON 往返后轮廓顶点数一致", back.Parts[0].Outer.Count == 4,
                  "实际 " + back.Parts[0].Outer.Count);
            Check("JSON 往返后中文块名未乱码", back.Parts[0].BlockName == "侧板",
                  "实际 " + back.Parts[0].BlockName);
            Check("派生属性未被写出（SignedArea/Count 不应出现）",
                  json.IndexOf("SignedArea", StringComparison.Ordinal) < 0 &&
                  json.IndexOf("\"Count\"", StringComparison.Ordinal) < 0, "");

            string preview = json.Length > 320 ? json.Substring(0, 320) + "..." : json;
            Console.WriteLine("    JSON 预览：\n" + preview);
        }

        // ------------------------------------------------------------------
        // 排样：用你实际导出的任务文件跑一遍
        // ------------------------------------------------------------------
        private static void TestNestRealJob()
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string[] files = Directory.Exists(dir)
                ? Directory.GetFiles(dir, "nestjob_*.json")
                : new string[0];

            if (files.Length == 0)
            {
                Console.WriteLine("  [SKIP] 桌面上没有 nestjob_*.json，跳过实图验证");
                return;
            }

            Array.Sort(files, (a, b) => File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a)));
            string path = files[0];
            Console.WriteLine("  实图任务：" + Path.GetFileName(path));

            var opts = new JsonSerializerOptions
            {
                IncludeFields = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };

            NestJob job;
            try { job = JsonSerializer.Deserialize<NestJob>(File.ReadAllText(path), opts); }
            catch (Exception ex)
            {
                Check("实图任务文件可解析", false, ex.Message);
                return;
            }

            NestResult r = NestEngine.Solve(job);
            Check("实图排样无错误", r.Error == null, r.Error ?? "");

            int placed = 0;
            foreach (SheetResult s in r.Sheets) placed += s.Items.Count;
            int demand = 0;
            double netArea = 0;
            double sheetW = 0, sheetH = 0;
            foreach (PartType p in job.Parts)
            {
                demand += p.Quantity;
                netArea += p.NetArea * p.Quantity;
            }
            if (job.Sheets.Count > 0)
            {
                // 用最大那张板算理论下限：实际只会更多，不会更少
                foreach (SheetSpec s in job.Sheets)
                    if (s.Width * s.Height > sheetW * sheetH) { sheetW = s.Width; sheetH = s.Height; }
            }

            Check("实图零件全部落位", placed == demand, placed + "/" + demand + " 件");

            if (sheetW > 0)
            {
                double usable = (sheetW - 2 * job.Settings.MarginMm) * (sheetH - 2 * job.Settings.MarginMm);
                int lower = (int)Math.Ceiling(netArea / usable - 1e-9);
                // 面积下限是物理极限；超过下限 2 张说明算法或间距设置有问题
                Check("实图张数在合理区间（面积下限 ~ 下限+2）",
                      r.Sheets.Count >= lower && r.Sheets.Count <= lower + 2,
                      "净面积 " + (netArea / 1e6).ToString("F2") + " m²，下限 " + lower +
                      " 张，实际 " + r.Sheets.Count + " 张");
                Console.WriteLine("    理论面积下限 " + lower + " 张（" + sheetW.ToString("F0") + "x" +
                                  sheetH.ToString("F0") + "，留边 " + job.Settings.MarginMm + "mm）");
            }

            Console.WriteLine("    耗时 " + r.ElapsedMs + " ms，总利用率 " + r.TotalUtilization.ToString("P2"));
            foreach (SheetResult s in r.Sheets)
            {
                Console.WriteLine("    板#" + (s.Index + 1) + " " + s.SheetName +
                                  " 利用率 " + s.Utilization.ToString("P2"));
                foreach (Placement pl in s.Items)
                {
                    PartType pt = FindPart(job, pl.PartTypeId);
                    Console.WriteLine(string.Format("      {0,-5} 句柄 {1,-6} ({2,7:0.0}, {3,7:0.0})  旋{4,3:0}°  尺寸 {5:0.0}x{6:0.0}",
                        pl.PartTypeId, pl.Handle ?? "-", pl.X, pl.Y, pl.RotationDeg,
                        pl.RotationDeg == 90 ? pt.Height : pt.Width,
                        pl.RotationDeg == 90 ? pt.Width : pt.Height));
                }
            }

            VerifyGeometry(job, r, "实图");
        }

        // ------------------------------------------------------------------
        // 排样：合成压力测试（400 件，含 L 形异形件）
        // ------------------------------------------------------------------
        private static void TestNestStress()
        {
            var job = new NestJob { BatchId = "STRESS", Unit = "mm" };
            job.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            job.Sheets.Add(new SheetSpec { Name = "1220x2250", Width = 1220, Height = 2250 });
            job.Sheets.Add(new SheetSpec { Name = "1220x3050", Width = 1220, Height = 3050 });
            job.Settings.SpacingMm = 0;            // 与新默认一致：共边
            job.Settings.AllowRotate90 = true;     // 先量"能转"时的上限

            var rnd = new Random(20261115);
            double[] widths = { 400, 450, 500, 564, 600, 645.4, 700, 800, 900, 1000 };
            double[] heights = { 300, 350, 400, 500, 600, 711, 776, 900 };

            int id = 0, total = 0;
            for (int i = 0; i < 28; i++)
            {
                double w = widths[rnd.Next(widths.Length)];
                double h = heights[rnd.Next(heights.Length)];
                int qty = rnd.Next(8, 22);

                var p = new PartType
                {
                    Id = "P" + (++id).ToString("000"),
                    BlockName = "合成板" + id,
                    Width = w,
                    Height = h,
                    Quantity = qty,
                    NetArea = w * h * 0.995   // 与实图一致：带角部台阶的板
                };
                p.Outer = Rect(0, 0, w, h);
                job.Parts.Add(p);
                total += qty;
            }

            NestResult r = NestEngine.Solve(job);
            Check("压测排样无错误", r.Error == null, r.Error ?? "");

            int placed = 0;
            foreach (SheetResult s in r.Sheets) placed += s.Items.Count;
            Check("压测 400 件全部落位", placed == total, placed + "/" + total + " 件");
            Check("压测利用率 > 80%", r.TotalUtilization > 0.80, r.TotalUtilization.ToString("P2"));
            Check("压测耗时 < 3s", r.ElapsedMs < 3000, r.ElapsedMs + " ms");

            Console.WriteLine("    " + total + " 件 → " + r.Sheets.Count + " 张板，利用率 " +
                              r.TotalUtilization.ToString("P2") + "，耗时 " + r.ElapsedMs + " ms");
            if (r.Warnings != null)
                foreach (string w in r.Warnings) Console.WriteLine("    ! " + w);
            foreach (SheetResult s in r.Sheets)
                Console.WriteLine("    板#" + (s.Index + 1) + " " + s.SheetName + "  件数 " +
                                  s.Items.Count + "  利用率 " + s.Utilization.ToString("P2"));

            VerifyGeometry(job, r, "压测");

            // ---- 同批零件、默认不旋转（面板默认状态）再跑一次，量化"不转"的代价 ----
            job.Settings.AllowRotate90 = false;
            NestResult r2 = NestEngine.Solve(job);

            int placed2 = 0;
            foreach (SheetResult s in r2.Sheets) placed2 += s.Items.Count;

            Check("不旋转压测无错误", r2.Error == null, r2.Error ?? "");
            Check("不旋转压测全部落位", placed2 == total, placed2 + "/" + total + " 件");
            Check("不旋转利用率 > 65%", r2.TotalUtilization > 0.65, r2.TotalUtilization.ToString("P2"));

            double delta = r.TotalUtilization - r2.TotalUtilization;
            Console.WriteLine("    不旋转： " + r2.Sheets.Count + " 张板，利用率 " +
                              r2.TotalUtilization.ToString("P2") +
                              "（比可转低 " + (delta * 100).ToString("F1") + " 个点，" +
                              "多 " + (r2.Sheets.Count - r.Sheets.Count) + " 张板）");

            VerifyGeometry(job, r2, "不旋转压测");
        }

        // ------------------------------------------------------------------
        // 规格择优：逐件贪心会一律开最小板，导致主目标（张数）反而变差
        // ------------------------------------------------------------------
        private static void TestSpecSelection()
        {
            // 1000x600 的件：2250 一板 3 件、2440 四件、3050 五件。
            // 只跑贪心的话 2250 永远装得下，2440/3050 一辈子开不出来。
            NestJob Build(List<SheetSpec> specs)
            {
                var job = new NestJob { BatchId = "SPEC", Unit = "mm" };
                job.Sheets.AddRange(specs);
                job.Settings.SpacingMm = 0;
                job.Settings.AllowRotate90 = false;   // 与新默认一致

                var p = new PartType
                {
                    Id = "P001",
                    BlockName = "合成板1",
                    Width = 1000,
                    Height = 600,
                    Quantity = 200,
                    NetArea = 1000 * 600
                };
                p.Outer = Rect(0, 0, 1000, 600);
                job.Parts.Add(p);
                return job;
            }

            var all = new List<SheetSpec>
            {
                new SheetSpec { Name = "1220x2250", Width = 1220, Height = 2250 },
                new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 },
                new SheetSpec { Name = "1220x3050", Width = 1220, Height = 3050 }
            };

            NestResult multi = NestEngine.Solve(Build(all));
            NestResult only = NestEngine.Solve(Build(new List<SheetSpec> { all[0] }));

            // 这批料全是 1000x600，2250 就够。用更大的板**只在"张数更少且总用料更省"时**允许：
            // 大板每层装得多，3050 反而比 2250 省料；但绝不能"少一张板、多买一堆料"。
            double AreaOf(NestResult rr)
            {
                double a = 0;
                foreach (SheetResult ss in rr.Sheets) a += ss.Width * ss.Height;
                return a;
            }

            Check("规格择优：三规格不多于只用 1220x2250",
                  multi.Sheets.Count <= only.Sheets.Count,
                  multi.Sheets.Count + " 张 vs " + only.Sheets.Count + " 张");
            Check("规格择优：改大板不能多买料",
                  AreaOf(multi) <= AreaOf(only) + 1.0,
                  (AreaOf(multi) / 1e6).ToString("F2") + " m² vs " +
                  (AreaOf(only) / 1e6).ToString("F2") + " m²（只用 2250）");
            Check("规格择优：三规格全部落位", CountPlaced(multi) == 200,
                  CountPlaced(multi) + "/200 件");

            // 取舍必须报出来，否则用户只看利用率会以为方案变差了。
            // 大板优先之后，"张数最少"和"用料最省"经常是同一个解，
            // 这时没有取舍可报；只有两个口径真的算出不同结果才要求提示。
            bool toldTradeoff = false;
            if (multi.Warnings != null)
                foreach (string w in multi.Warnings)
                    if (w.Contains("省料优先")) { toldTradeoff = true; break; }

            NestJob areaJob = Build(all);
            areaJob.Settings.Objective = "area";
            NestResult byArea = NestEngine.Solve(areaJob);
            bool diverged = byArea.Sheets.Count != multi.Sheets.Count;

            Console.WriteLine("    三规格 " + multi.Sheets.Count + " 张（" +
                              multi.Sheets[0].SheetName + "），只用 2250 需 " +
                              only.Sheets.Count + " 张；省料口径 " + byArea.Sheets.Count + " 张");
            Check("规格择优：两口径有分歧时必须报出", !diverged || toldTradeoff,
                  diverged ? "张数 " + multi.Sheets.Count + " vs 省料 " + byArea.Sheets.Count + "，但没提示"
                           : "两口径同解，无需提示");
        }

        private static int CountPlaced(NestResult r)
        {
            int n = 0;
            foreach (SheetResult s in r.Sheets) n += s.Items.Count;
            return n;
        }

        private static string SpecMixOf(NestResult r)
        {
            var mix = new Dictionary<string, int>();
            foreach (SheetResult s in r.Sheets)
            {
                if (mix.ContainsKey(s.SheetName)) mix[s.SheetName]++;
                else mix[s.SheetName] = 1;
            }

            var parts = new List<string>();
            foreach (KeyValuePair<string, int> kv in mix) parts.Add(kv.Key + "×" + kv.Value);
            parts.Sort(StringComparer.Ordinal);
            return string.Join(" + ", parts);
        }

        private static bool AllSheetsAre(NestResult r, string name)
        {
            if (r.Sheets.Count == 0) return false;
            foreach (SheetResult s in r.Sheets) if (s.SheetName != name) return false;
            return true;
        }

        private static bool HasSheet(NestResult r, string name)
        {
            foreach (SheetResult s in r.Sheets) if (s.SheetName == name) return true;
            return false;
        }

        // ------------------------------------------------------------------
        // 规格选择：大板只在"非它不可"时开，且开出来必须被填满
        // ------------------------------------------------------------------
        private static void TestSheetPreferLarge()
        {
            Console.WriteLine("\n-- 规格选择：大板只装非它不可的件 --");

            // 现场那类料：大件 500x2500 只有 3050 装得下（2440 扣留边后高 2430），
            // 其余 100 件 300x2000 用 2440 就够。
            // 期望：3050 只开 1 张装那个大件，空隙立刻被小件填满；
            // 剩下的小件全部走 2440，而不是每件都各自开一张 3050。
            NestJob Build(int smallQty, bool preferLarge)
            {
                var job = new NestJob { BatchId = "LARGE", Unit = "mm" };
                job.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
                job.Sheets.Add(new SheetSpec { Name = "1220x3050", Width = 1220, Height = 3050 });
                job.Settings.SpacingMm = 0;
                job.Settings.MarginMm = 5;
                job.Settings.AllowRotate90 = false;
                job.Settings.SheetPreferLarge = preferLarge;
                job.Settings.RotateKeywords = new List<string>();

                var big = new PartType
                {
                    Id = "BIG", BlockName = "大件500x2500", Width = 500, Height = 2500,
                    Quantity = 1, NetArea = 500 * 2500
                };
                big.Outer = Rect(0, 0, 500, 2500);
                job.Parts.Add(big);

                if (smallQty > 0)
                {
                    var s = new PartType
                    {
                        Id = "S", BlockName = "小件300x2000", Width = 300, Height = 2000,
                        Quantity = smallQty, NetArea = 300 * 2000
                    };
                    s.Outer = Rect(0, 0, 300, 2000);
                    job.Parts.Add(s);
                }
                return job;
            }

            NestResult mixed = NestEngine.Solve(Build(100, true));

            int giant = 0, small = 0;
            foreach (SheetResult s in mixed.Sheets)
                if (s.SheetName == "1220x3050") giant++; else small++;
            Check("大板只开非它不可的那张", giant == 1, giant + " 张 3050");
            Check("大板立刻被小件填满", mixed.Sheets[0].Items.Count >= 3,
                  mixed.Sheets[0].Items.Count + " 件（大件 + 填满空隙的小件）");
            Check("剩料改走 2440", small == 25, small + " 张 2440");
            Check("全部件都落位", CountPlaced(mixed) == 101, CountPlaced(mixed) + "/101 件");
            Check("大板利用率不低于 60%", mixed.Sheets[0].BboxCoverage >= 0.60,
                  mixed.Sheets[0].BboxCoverage.ToString("P1"));

            // 没有任何超幅件时，大板一张都不该开 —— 这是"大板优先"最容易跑偏的地方：
            // 它只该决定"需要多大的板"，不该让能进小板的件去占大板
            // 一批纯小件：都在小板能力范围内
            var pure = new NestJob { BatchId = "PURE", Unit = "mm" };
            pure.Sheets.Add(new SheetSpec { Name = "1220x2250", Width = 1220, Height = 2250 });
            pure.Sheets.Add(new SheetSpec { Name = "1220x3050", Width = 1220, Height = 3050 });
            pure.Settings.SpacingMm = 0;
            pure.Settings.MarginMm = 5;
            pure.Settings.AllowRotate90 = false;
            pure.Settings.SheetPreferLarge = true;
            pure.Settings.RotateKeywords = new List<string>();
            var p1 = new PartType
            {
                Id = "P", BlockName = "小件1000x600", Width = 1000, Height = 600,
                Quantity = 20, NetArea = 1000 * 600
            };
            p1.Outer = Rect(0, 0, 1000, 600);
            pure.Parts.Add(p1);

            NestResult pureSmall = NestEngine.Solve(pure);
            // 20 件 1000x600：2250 每张 3 件（7 张、19.2 m²），3050 每张 5 件（4 张、14.9 m²）。
            // 用大板反而更省料，允许；但张数必须真的更少，否则就是白占大板。
            Check("没有超幅件：改用大板必须张数更少",
                  !HasSheet(pureSmall, "1220x3050") || pureSmall.Sheets.Count <= 6,
                  SpecMixOf(pureSmall) + "，" + pureSmall.Sheets.Count + " 张");
            Check("纯小件全部落位", CountPlaced(pureSmall) == 20, CountPlaced(pureSmall) + "/20 件");

            // 超幅件 1000x2500：2440 和 2250 都装不下，两种策略都必须落到 3050
            var tall = new NestJob { BatchId = "TALL", Unit = "mm" };
            tall.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            tall.Sheets.Add(new SheetSpec { Name = "1220x3050", Width = 1220, Height = 3050 });
            tall.Settings.SpacingMm = 0;
            tall.Settings.MarginMm = 5;
            tall.Settings.AllowRotate90 = false;
            tall.Settings.RotateKeywords = new List<string>();

            var t1 = new PartType
            {
                Id = "T", BlockName = "超幅1000x2500", Width = 1000, Height = 2500,
                Quantity = 2, NetArea = 1000 * 2500
            };
            t1.Outer = Rect(0, 0, 1000, 2500);
            tall.Parts.Add(t1);

            foreach (bool prefer in new[] { true, false })
            {
                tall.Settings.SheetPreferLarge = prefer;
                NestResult tr = NestEngine.Solve(tall);
                Check("超幅件两种策略都只能用 3050" + (prefer ? "（大板优先）" : "（小板优先）"),
                      HasSheet(tr, "1220x3050") && !HasSheet(tr, "1220x2440"), SpecMixOf(tr));
            }

            // 比所有板都宽的件：必须直接说清是哪件、差多少，而不是笼统"排不出来"
            var tooBig = new NestJob { BatchId = "BIGPART", Unit = "mm" };
            tooBig.Sheets.Add(new SheetSpec { Name = "1220x3050", Width = 1220, Height = 3050 });
            tooBig.Settings.MarginMm = 5;
            var w1 = new PartType
            {
                Id = "W", BlockName = "超宽件1500x1000", Width = 1500, Height = 1000,
                Quantity = 1, NetArea = 1500 * 1000
            };
            w1.Outer = Rect(0, 0, 1500, 1000);
            tooBig.Parts.Add(w1);

            NestResult bad = NestEngine.Solve(tooBig);
            Check("超幅件报错带件名", bad.Error != null && bad.Error.Contains("超宽件1500x1000"),
                  bad.Error ?? "(没有报错)");
            Check("超幅件报错带缺口尺寸", bad.Error != null && bad.Error.Contains("1210"),
                  bad.Error ?? "");

            Console.WriteLine("    500x2500 + 100x(300x2000)：" + SpecMixOf(mixed) +
                              "，首张 " + mixed.Sheets[0].Items.Count + " 件 " +
                              mixed.Sheets[0].BboxCoverage.ToString("P1"));
            Console.WriteLine("    纯小件（2250+3050）：" + SpecMixOf(pureSmall));
        }


        // ------------------------------------------------------------------
        // 方案对比：多个候选必须各自成立、互有区别、推荐项可信
        // ------------------------------------------------------------------
        private static void TestPlanCompare()
        {
            var job = new NestJob { BatchId = "PLANS", Unit = "mm" };
            job.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            job.Sheets.Add(new SheetSpec { Name = "1220x2250", Width = 1220, Height = 2250 });
            job.Sheets.Add(new SheetSpec { Name = "1220x3050", Width = 1220, Height = 3050 });
            job.Settings.SpacingMm = 0;
            job.Settings.MarginMm = 5;
            job.Settings.AllowRotate90 = false;   // 面板默认：不转 → 应额外给出「全转 90°」方案

            var rnd = new Random(20261119);
            double[] ws = { 645.4, 600, 330.6, 500, 400, 800 };
            double[] hs = { 711, 776, 600, 450, 900, 500 };
            int id = 0, total = 0;

            for (int i = 0; i < 12; i++)
            {
                double w = ws[rnd.Next(ws.Length)];
                double h = hs[rnd.Next(hs.Length)];
                int qty = rnd.Next(5, 16);

                var p = new PartType
                {
                    Id = "P" + (++id).ToString("000"),
                    BlockName = "合成板" + id,
                    Width = w,
                    Height = h,
                    Quantity = qty,
                    NetArea = w * h * 0.995
                };
                p.Outer = Rect(0, 0, w, h);
                job.Parts.Add(p);
                total += qty;
            }

            List<NestPlan> plans = NestPlanner.Compare(job);

            Check("方案对比：至少给出 3 个候选", plans.Count >= 3, plans.Count + " 个");
            Check("方案对比：每个候选都排出了结果",
                  plans.TrueForAll(p => !p.HasError),
                  plans.Find(p => p.HasError) == null ? "" :
                      plans.Find(p => p.HasError).Name + " : " + plans.Find(p => p.HasError).Result.Error);

            // 每个候选都必须能落到板上：方案对比最容易出的错是
            // 某个变体的覆盖参数没生效，结果看着像"排好了"但其实不合工艺
            foreach (NestPlan p in plans)
            {
                if (p.HasError) continue;
                Check("方案 " + p.Id + "「" + p.Name + "」件数完整",
                      CountPlaced(p.Result) == total,
                      CountPlaced(p.Result) + "/" + total);
                VerifyGeometry(job, p.Result, "方案" + p.Id);
            }

            // 同解去重：不能出现两个张数、规格、摆法都一样的方案
            var sigs = new List<string>();
            foreach (NestPlan p in plans)
                sigs.Add(p.SheetCount + "|" + p.SpecMix + "|" + Math.Round(p.Utilization * 10000));
            Check("方案对比：无重复方案", sigs.Count == new HashSet<string>(sigs).Count,
                  sigs.Count + " 个签名 / " + new HashSet<string>(sigs).Count + " 个不同");

            // 推荐项：必须唯一，且不能是改工艺前提的那个
            List<NestPlan> rec = plans.FindAll(p => p.IsRecommended);
            Check("方案对比：恰好推荐 1 个", rec.Count == 1, rec.Count + " 个");
            Check("方案对比：推荐项没有改工艺前提",
                  rec.Count == 1 && !rec[0].ChangesCraft,
                  rec.Count == 1 ? rec[0].Name : "-");

            // 省料口径：用料面积必须不大于基准。
            // 注意同解会被合并进基准（SameAs），此时"不差于"是平凡成立的，
            // 不能因为查不到同名行就判失败 —— 那是在测去重实现，不是在测口径。
            NestPlan basePlan = plans.Find(p => p.Name == "基准");
            NestPlan areaPlan = plans.Find(p => p.Name == "省料优先");
            bool areaMerged = basePlan != null && basePlan.SameAs.Contains("省料优先");

            Check("方案对比：有基准方案", basePlan != null, "");
            Check("方案对比：省料方案用料 <= 基准",
                  areaMerged ||
                  (areaPlan != null && basePlan != null && areaPlan.SheetArea <= basePlan.SheetArea + 1e-6),
                  areaMerged ? "与基准同解" :
                      (areaPlan == null ? "缺失" :
                          areaPlan.SheetArea.ToString("F3") + " vs " + basePlan.SheetArea.ToString("F3") + " m²"));

            // 放开旋转不应让张数变多（宁可不变，也不可能更差）
            NestPlan rot = plans.Find(p => p.Name == "全转 90°");
            Check("方案对比：不转时给出「全转 90°」方案", rot != null, "");
            Check("方案对比：全转方案张数不多于基准",
                  rot != null && basePlan != null && rot.SheetCount <= basePlan.SheetCount,
                  rot == null ? "-" : rot.SheetCount + " vs " + basePlan.SheetCount + " 张");

            // 仅某规格：规格构成必须只有那一种
            List<NestPlan> single = plans.FindAll(p => p.Name.StartsWith("仅 "));
            Check("方案对比：给出仅某规格的方案", single.Count > 0, single.Count + " 个");
            bool pure = true;
            foreach (NestPlan p in single)
                if (!p.HasError && p.SpecMix.Contains("+")) pure = false;
            Check("方案对比：仅某规格方案确实只用一种板", pure, "");

            Console.WriteLine("    " + total + " 件 → " + plans.Count + " 个候选方案：");
            foreach (NestPlan p in plans)
            {
                Console.WriteLine("      " + p.Id + " " + (p.IsRecommended ? "★" : " ") +
                                  " " + p.Name.PadRight(12) +
                                  p.SheetCount.ToString().PadLeft(3) + " 张  " +
                                  p.Utilization.ToString("P1").PadLeft(6) + "  " +
                                  p.SheetArea.ToString("F2").PadLeft(7) + " m²  " + p.SpecMix +
                                  (p.ChangesCraft ? "  [!工艺]" : "") +
                                  (p.SameAs.Count > 0 ? "  (同解:" + string.Join("/", p.SameAs) + ")" : ""));
            }
        }

        /// <summary>几何校验：这是排样引擎唯一真正重要的正确性证明。
        /// 越界或重叠任何一项不通过，说明结果不可用。</summary>
        private static void VerifyGeometry(NestJob job, NestResult r, string tag)
        {
            bool inBounds = true, noOverlap = true, respectsMargin = true;
            string firstBad = "";
            string firstMarginBad = "";
            double margin = job.Settings.MarginMm > 0 ? job.Settings.MarginMm : 0;

            foreach (SheetResult s in r.Sheets)
            {
                var boxes = new List<double[]>();
                foreach (Placement pl in s.Items)
                {
                    PartType pt = FindPart(job, pl.PartTypeId);
                    if (pt == null) { inBounds = false; firstBad = "找不到品种 " + pl.PartTypeId; continue; }

                    double w = pl.RotationDeg == 90 ? pt.Height : pt.Width;
                    double h = pl.RotationDeg == 90 ? pt.Width : pt.Height;

                    if (pl.X < -1e-6 || pl.Y < -1e-6 ||
                        pl.X + w > s.Width + 1e-6 || pl.Y + h > s.Height + 1e-6)
                    {
                        inBounds = false;
                        firstBad = pl.PartTypeId + " 越界 (" + pl.X.ToString("F1") + "," + pl.Y.ToString("F1") +
                                   ") " + w.ToString("F1") + "x" + h.ToString("F1");
                    }

                    // 留边：四边都要守住。只查左边会被"贴着右边切不出来"这种问题漏过去
                    if (pl.X < margin - 1e-6 || pl.Y < margin - 1e-6 ||
                        pl.X + w > s.Width - margin + 1e-6 ||
                        pl.Y + h > s.Height - margin + 1e-6)
                    {
                        respectsMargin = false;
                        firstMarginBad = pl.PartTypeId + " 侵入留边区 (" +
                                         pl.X.ToString("F2") + "," + pl.Y.ToString("F2") + ") " +
                                         w.ToString("F1") + "x" + h.ToString("F1") +
                                         "，留边 " + margin.ToString("F1");
                    }

                    boxes.Add(new[] { pl.X, pl.Y, pl.X + w, pl.Y + h });
                }

                for (int i = 0; i < boxes.Count; i++)
                    for (int j = i + 1; j < boxes.Count; j++)
                    {
                        double ox = Math.Min(boxes[i][2], boxes[j][2]) - Math.Max(boxes[i][0], boxes[j][0]);
                        double oy = Math.Min(boxes[i][3], boxes[j][3]) - Math.Max(boxes[i][1], boxes[j][1]);
                        if (ox > 1e-6 && oy > 1e-6)
                        {
                            noOverlap = false;
                            firstBad = "板#" + (s.Index + 1) + " 第 " + i + "/" + j + " 件重叠 " +
                                       ox.ToString("F3") + "x" + oy.ToString("F3") + " mm";
                        }
                    }
            }

            Check(tag + "：所有零件在板内", inBounds, inBounds ? "" : firstBad);
            Check(tag + "：零件之间无重叠", noOverlap, noOverlap ? "" : firstBad);
            Check(tag + "：零件避开 " + margin.ToString("0.#") + "mm 留边", respectsMargin,
                  respectsMargin ? "" : firstMarginBad);
        }

        // ------------------------------------------------------------------
        // 留边：零件必须落在 [margin, 板幅-margin] 区间内，四边都要守住
        // ------------------------------------------------------------------
        private static void TestMargin()
        {
            NestJob job = MakeGridJob(20);
            NestResult r = NestEngine.Solve(job);
            Check("留边 20mm 排样无错误", r.Error == null, r.Error ?? "");
            if (r.Error != null) return;

            double minX = double.MaxValue, minY = double.MaxValue;
            double maxRight = 0, maxTop = 0;

            foreach (SheetResult s in r.Sheets)
                foreach (Placement pl in s.Items)
                {
                    PartType pt = FindPart(job, pl.PartTypeId);
                    double w = pl.RotationDeg == 90 ? pt.Height : pt.Width;
                    double h = pl.RotationDeg == 90 ? pt.Width : pt.Height;

                    minX = Math.Min(minX, pl.X);
                    minY = Math.Min(minY, pl.Y);
                    maxRight = Math.Max(maxRight, pl.X + w);
                    maxTop = Math.Max(maxTop, pl.Y + h);
                }

            Check("留边：左侧最小 X >= 20mm", minX >= 20 - 1e-6, "实测 " + minX.ToString("F3") + " mm");
            Check("留边：下侧最小 Y >= 20mm", minY >= 20 - 1e-6, "实测 " + minY.ToString("F3") + " mm");
            Check("留边：右侧余量 >= 20mm", maxRight <= 1220 - 20 + 1e-6,
                  "最右 " + maxRight.ToString("F3") + " / 允许 " + (1220 - 20).ToString("F1"));
            Check("留边：上侧余量 >= 20mm", maxTop <= 2440 - 20 + 1e-6,
                  "最上 " + maxTop.ToString("F3") + " / 允许 " + (2440 - 20).ToString("F1"));

            // 留边吃掉可用面积，张数只能持平或变多 —— 变少说明坐标被重复偏移了
            NestResult r0 = NestEngine.Solve(MakeGridJob(0));
            Check("留边 20mm 的张数不少于无留边", r.Sheets.Count >= r0.Sheets.Count,
                  "留边 " + r.Sheets.Count + " 张 vs 无留边 " + r0.Sheets.Count + " 张");

            Console.WriteLine("    留边 20mm：" + r.Sheets.Count + " 张，利用率 " + r.TotalUtilization.ToString("P2"));
            VerifyGeometry(job, r, "留边");
        }

        private static NestJob MakeGridJob(double margin)
        {
            var job = new NestJob { BatchId = "MARGIN", Unit = "mm" };
            job.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            job.Settings.SpacingMm = 0.2;
            job.Settings.MarginMm = margin;

            for (int i = 0; i < 6; i++)
            {
                var p = new PartType
                {
                    Id = "P00" + (i + 1),
                    BlockName = "件" + (i + 1),
                    Width = 500,
                    Height = 400,
                    NetArea = 200000,
                    Quantity = 4
                };
                p.Outer = Rect(0, 0, 500, 400);
                job.Parts.Add(p);
            }
            return job;
        }

        // ------------------------------------------------------------------
        // 关键字白名单：全局关掉旋转后，命中关键字的件仍然转
        // ------------------------------------------------------------------
        private static void TestKeywordRotation()
        {
            Check("关键字识别：顶包边命中", RotationPolicy.IsForcedRotate("顶包边-2611060", null), "");
            Check("关键字识别：中横框命中", RotationPolicy.IsForcedRotate("中横框A", null), "");
            Check("关键字识别：普通件不命中", !RotationPolicy.IsForcedRotate("普通侧板", null), "");

            // 板 600 宽：1100x400 不转放不下，转 90° 后 400x1100 刚好塞进去
            NestJob job = MakeRotateJob("顶包边-1200");
            NestResult r = NestEngine.Solve(job);

            bool rotated = r.Error == null && r.Sheets.Count == 1 &&
                           r.Sheets[0].Items.Count == 1 &&
                           Math.Abs(r.Sheets[0].Items[0].RotationDeg - 90) < 1e-6;

            Check("全局关闭旋转时，关键字段仍可转 90°", rotated,
                  r.Error ?? ("张数 " + r.Sheets.Count + "，旋转 " +
                              (r.Sheets.Count > 0 && r.Sheets[0].Items.Count > 0
                                  ? r.Sheets[0].Items[0].RotationDeg.ToString("F0") + "°" : "-")));

            // 同样的零件换个名字，全局关闭后就应该放不下
            NestJob job2 = MakeRotateJob("普通侧板");
            NestResult r2 = NestEngine.Solve(job2);
            Check("全局关闭旋转时，普通件不放倒（放不下应报错）", r2.Error != null,
                  r2.Error == null ? "意外排成功，可能悄悄转了 90°" : r2.Error);

            // 全局打开时，普通件也能转
            job2.Settings.AllowRotate90 = true;
            NestResult r3 = NestEngine.Solve(job2);
            Check("全局打开旋转时，普通件可转 90°",
                  r3.Error == null && r3.Sheets.Count == 1 &&
                  Math.Abs(r3.Sheets[0].Items[0].RotationDeg - 90) < 1e-6,
                  r3.Error ?? "");
        }

        private static NestJob MakeRotateJob(string blockName)
        {
            var job = new NestJob { BatchId = "KW", Unit = "mm" };
            job.Sheets.Add(new SheetSpec { Name = "600x1220", Width = 600, Height = 1220 });
            job.Settings.AllowRotate90 = false;
            job.Settings.MarginMm = 5;
            job.Settings.SpacingMm = 0;

            var p = new PartType
            {
                Id = "P001",
                BlockName = blockName,
                Width = 1100,
                Height = 400,
                NetArea = 440000,
                Quantity = 1
            };
            p.Outer = Rect(0, 0, 1100, 400);
            job.Parts.Add(p);
            return job;
        }

        // ------------------------------------------------------------------
        // 跟随文字句柄：按实例传递，且不能串位
        // ------------------------------------------------------------------
        private static void TestTextHandles()
        {
            var job = new NestJob { BatchId = "TEXT", Unit = "mm" };
            job.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            job.Settings.MarginMm = 5;

            var p = new PartType
            {
                Id = "P001",
                BlockName = "顶包边",
                Width = 400,
                Height = 300,
                NetArea = 120000,
                Quantity = 3
            };
            p.Outer = Rect(0, 0, 400, 300);

            p.Handles.AddRange(new[] { "A1", "A2", "A3" });
            p.TextHandles.AddRange(new[] { "T1,T2", "", "T3" });   // 第二件没有文字
            job.Parts.Add(p);

            NestResult r = NestEngine.Solve(job);
            Check("文字句柄场景排样无错误", r.Error == null, r.Error ?? "");
            if (r.Error != null) return;

            var byHandle = new Dictionary<string, Placement>();
            foreach (SheetResult s in r.Sheets)
                foreach (Placement pl in s.Items)
                    if (pl.Handle != null) byHandle[pl.Handle] = pl;

            Check("三件都已落位", byHandle.Count == 3, byHandle.Count + " 件");

            int c1 = byHandle.ContainsKey("A1") ? byHandle["A1"].TextHandles.Count : -1;
            int c2 = byHandle.ContainsKey("A2") ? byHandle["A2"].TextHandles.Count : -1;
            int c3 = byHandle.ContainsKey("A3") ? byHandle["A3"].TextHandles.Count : -1;

            Check("第 1 件带 2 条文字", c1 == 2, "实际 " + c1);
            Check("第 2 件不带文字（空串不产生句柄）", c2 == 0, "实际 " + c2);
            Check("第 3 件带 1 条文字", c3 == 1, "实际 " + c3);
            Check("文字句柄未串位",
                  byHandle.ContainsKey("A3") && byHandle["A3"].TextHandles.Contains("T3"), "");

            VerifyGeometry(job, r, "文字");
        }

        private static PartType FindPart(NestJob job, string id)
        {
            foreach (PartType p in job.Parts) if (p.Id == id) return p;
            return null;
        }

        // ------------------------------------------------------------------
        private static Contour Rect(double x, double y, double w, double h)
        {
            return new Contour(new[]
            {
                new Vec2(x, y), new Vec2(x + w, y),
                new Vec2(x + w, y + h), new Vec2(x, y + h)
            });
        }

        private static Contour LShape(double x, double y)
        {
            return new Contour(new[]
            {
                new Vec2(x, y), new Vec2(x + 300, y), new Vec2(x + 300, y + 100),
                new Vec2(x + 120, y + 100), new Vec2(x + 120, y + 260), new Vec2(x, y + 260)
            });
        }

        private static void Check(string name, bool ok, string detail)
        {
            if (ok)
            {
                Console.WriteLine("  [PASS] " + name + (string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")"));
            }
            else
            {
                _failed++;
                Console.WriteLine("  [FAIL] " + name + "  " + detail);
            }
        }

        // ------------------------------------------------------------------
        // 排样结果落位：插入点 → 每张板 / 每个零件的世界坐标
        // ------------------------------------------------------------------
        private static void TestInsertOrigin()
        {
            Console.WriteLine("\n-- 插入点落位 --");

            var result = new NestResult();
            result.Sheets.Add(new SheetResult { Index = 0, SheetName = "1220x2440", Width = 1220, Height = 2440 });
            result.Sheets.Add(new SheetResult { Index = 1, SheetName = "1220x2440", Width = 1220, Height = 2440 });
            result.Sheets.Add(new SheetResult { Index = 2, SheetName = "1220x3050", Width = 1220, Height = 3050 });

            var at = new Vec2(5000, 3000);

            Vec2 s0 = SheetLayout.SheetOrigin(result, 0, at);
            Check("第一张板左下角 = 插入点", Near(s0, 5000, 3000), s0.ToString());

            Vec2 s1 = SheetLayout.SheetOrigin(result, 1, at);
            Check("第二张板向右让 板宽+间隙", Near(s1, 5000 + 1220 + 300, 3000), s1.ToString());

            Vec2 s2 = SheetLayout.SheetOrigin(result, 2, at);
            Check("第三张板累加前两张宽度", Near(s2, 5000 + 2 * (1220 + 300), 3000), s2.ToString());

            // Y 方向必须跟着插入点走：只挪 X 不挪 Y 是这类改写最常见的漏
            Vec2 part = SheetLayout.ToWorld(result, 1, at, 100, 200);
            Check("零件 Y = 插入点 Y + 板内 Y", Near(part, 5000 + 1520 + 100, 3000 + 200), part.ToString());

            // 负坐标同样合法（图纸常画在原点左上），不能把负数当无效值丢掉
            Vec2 neg = SheetLayout.SheetOrigin(result, 0, new Vec2(-800, -600));
            Check("负插入点原样生效", Near(neg, -800, -600), neg.ToString());

            // 空结果不该抛
            Vec2 empty = SheetLayout.SheetOrigin(null, 0, at);
            Check("空结果返回插入点本身", Near(empty, 5000, 3000), empty.ToString());
        }

        // ------------------------------------------------------------------
        // 换方案重排时的朝向账本
        //
        // Placement.RotationDeg 是绝对朝向，写回只有 TransformBy（增量转）。
        // 少了这本账：上一版转过的 90° 留在块上，第二版再写 90° 就变 180°、
        // 写 0° 又转不回来，实际占位与 BoxW/BoxH 对不上 → 换方案后部分件重叠。
        // ------------------------------------------------------------------
        private static void TestPlacementRotation()
        {
            Console.WriteLine("\n-- 换方案重排的朝向账本 --");

            var t = new BlockOrientationTracker();

            // 首次应用：没记过账按 0°，要转 90° 就真的转 90°
            Check("首次：0° → 90° 补 +90°", Math.Abs(t.DeltaDeg("H1", 90) - 90) < 1e-9,
                  t.DeltaDeg("H1", 90).ToString());
            Check("首次：0° → 0° 不用转", Math.Abs(t.DeltaDeg("H1", 0)) < 1e-9,
                  t.DeltaDeg("H1", 0).ToString());

            // 第一版转了 90° 并按此记账
            t.Commit("H1", 90);
            Check("已转 90°：同方案再应用补 0°（幂等，不会越转越多）",
                  Math.Abs(t.DeltaDeg("H1", 90)) < 1e-9, t.DeltaDeg("H1", 90).ToString());

            // 换方案：新方案这件不转 → 必须把它转回去，而不是保持 90°（原重叠 bug）
            Check("换方案：90° → 0° 补 -90°（转回原朝向）",
                  Math.Abs(t.DeltaDeg("H1", 0) + 90) < 1e-9, t.DeltaDeg("H1", 0).ToString());

            t.Commit("H1", 0);
            Check("转回后再应用 0°：补 0°（不震荡）",
                  Math.Abs(t.DeltaDeg("H1", 0)) < 1e-9, t.DeltaDeg("H1", 0).ToString());
            Check("转回后切到 90°：补 +90°（不累计成 270°）",
                  Math.Abs(t.DeltaDeg("H1", 90) - 90) < 1e-9, t.DeltaDeg("H1", 90).ToString());

            // 多次来回切：净转角恒等于目标绝对朝向，不随切换次数漂移
            double net = 0;
            double[] plan = { 90, 0, 90, 90, 0, 0, 90 };
            foreach (double want in plan)
            {
                net += t.DeltaDeg("H1", want);
                t.Commit("H1", want);
            }
            Check("来回切换 7 次：累计净转角 = 最后目标 90°",
                  Math.Abs(net - 90) < 1e-9, "净转 " + net + "°");

            // 逐块独立：同批里另一件一直没转，不能被 H1 的账带偏
            t.Commit("H2", 0);
            Check("逐块独立：H2 未转，目标 0° 补 0°", Math.Abs(t.DeltaDeg("H2", 0)) < 1e-9, "");
            Check("逐块独立：H1 的账不影响 H2，目标 90° 仍补 +90°",
                  Math.Abs(t.DeltaDeg("H2", 90) - 90) < 1e-9, t.DeltaDeg("H2", 90).ToString());

            // 重新提取：读到的就是当前朝向，拿它当新基准 → 清零
            t.Commit("H3", 90);
            t.Rebase("H3");
            Check("重新提取后基准清零：目标 0° 不再补 -90°（保持当前朝向）",
                  Math.Abs(t.DeltaDeg("H3", 0)) < 1e-9, t.DeltaDeg("H3", 0).ToString());

            // 角度归一：-90 与 270 等价，360 不能变成 360 而应为 0
            Check("归一：-90 → 270", Math.Abs(BlockOrientationTracker.NormalizeDeg(-90) - 270) < 1e-9, "");
            Check("归一：720 → 0", Math.Abs(BlockOrientationTracker.NormalizeDeg(720)) < 1e-9, "");
            Check("归一：360-1e-12 归 0 而不是 360",
                  Math.Abs(BlockOrientationTracker.NormalizeDeg(360 - 1e-12)) < 1e-9, "");
            Check("最短差：0 → 270 是 -90（不是 +270）",
                  Math.Abs(BlockOrientationTracker.ShortestDelta(0, 270) + 90) < 1e-9,
                  BlockOrientationTracker.ShortestDelta(0, 270).ToString());
            Check("最短差：90 → 0 是 -90",
                  Math.Abs(BlockOrientationTracker.ShortestDelta(90, 0) + 90) < 1e-9, "");
            Check("最短差：空句柄不抛且按 0° 算",
                  Math.Abs(new BlockOrientationTracker().DeltaDeg(null, 90) - 90) < 1e-9, "");
        }

        private static bool Near(Vec2 p, double x, double y)
        {
            return Math.Abs(p.X - x) < 1e-6 && Math.Abs(p.Y - y) < 1e-6;
        }

        // ------------------------------------------------------------------
        // 面板参数持久化
        // ------------------------------------------------------------------
        // ------------------------------------------------------------------
        // 每张板的余料统计与提示
        //
        // 余料口径：板面积 − 零件包围盒。它回答的是"这块板还剩多大空地"，
        // 和按净面积算的利用率不是一回事（异形件的凹陷不算浪费）。
        // ------------------------------------------------------------------
        private static void TestFreeArea()
        {
            Console.WriteLine("\n-- 余料统计 --");

            var job = new NestJob { BatchId = "FREE", Unit = "mm" };
            job.Sheets.Add(new SheetSpec { Name = "1000x2000", Width = 1000, Height = 2000 });
            job.Settings.SpacingMm = 0;
            job.Settings.MarginMm = 0;
            job.Settings.AllowRotate90 = false;

            var a = new PartType
            {
                Id = "A", BlockName = "面板", Width = 500, Height = 500,
                Quantity = 4, NetArea = 250000
            };
            a.Outer = Rect(0, 0, 500, 500);

            // 折弯标记：又细又长，面积只有 38,000，装箱却要一整列高度。
            // 这类块同样参与排样，引擎不做任何按块名的筛选。
            var mark = new PartType
            {
                Id = "M", BlockName = "BEND_MARK_BLOCK_1", Width = 20, Height = 1900,
                Quantity = 1, NetArea = 38000
            };
            mark.Outer = Rect(0, 0, 20, 1900);

            job.Parts.Add(a);
            job.Parts.Add(mark);

            NestResult withMark = NestEngine.Solve(job);

            Check("又细又长的块也照样参与排样", CountPlaced(withMark) == 5, CountPlaced(withMark) + "/5 件");

            // 余料：500x500 x4 铺满 1000x2000 的一半
            SheetResult s0 = withMark.Sheets[0];
            Check("余料：包围盒占比约 50%", Math.Abs(s0.BboxCoverage - 0.5) < 0.05,
                  s0.BboxCoverage.ToString("P1"));
            Check("余料：面积算对",
                  Math.Abs(s0.FreeArea - (1000 * 2000 - 4 * 250000 - 20 * 1900)) < 1.0,
                  s0.FreeArea.ToString("F0") + " mm²");

            // 一张板只放一件小料 → 必须被点名，否则"为什么另开一张板"就无从解释
            var thinJob = new NestJob { BatchId = "THIN", Unit = "mm" };
            thinJob.Sheets.Add(new SheetSpec { Name = "1000x2000", Width = 1000, Height = 2000 });
            thinJob.Settings.MarginMm = 0;
            var one = new PartType
            {
                Id = "A", BlockName = "面板", Width = 500, Height = 500,
                Quantity = 1, NetArea = 250000
            };
            one.Outer = Rect(0, 0, 500, 500);
            thinJob.Parts.Add(one);

            NestResult thin = NestEngine.Solve(thinJob);
            bool thinTold = false;
            foreach (string w in thin.Warnings)
                if (w.Contains("余料偏大")) { thinTold = true; break; }
            Check("余料偏大的板会被点名", thinTold, thin.Warnings.Count + " 条提示");

            // 旋转件的落位尺寸要跟着换，否则余料算的是原始尺寸，越算越偏
            var job2 = new NestJob { BatchId = "ROT", Unit = "mm" };
            job2.Sheets.Add(new SheetSpec { Name = "1000x1000", Width = 1000, Height = 1000 });
            job2.Settings.MarginMm = 0;
            job2.Settings.AllowRotate90 = true;
            var tall = new PartType
            {
                Id = "T", BlockName = "竖条", Width = 300, Height = 900,
                Quantity = 1, NetArea = 270000
            };
            tall.Outer = Rect(0, 0, 300, 900);
            job2.Parts.Add(tall);
            NestResult r2 = NestEngine.Solve(job2);

            Placement p0 = r2.Sheets[0].Items[0];
            double w2 = p0.BoxW, h2 = p0.BoxH;
            Check("落位尺寸与旋转一致",
                  (Math.Abs(w2 - 300) < 1e-6 && Math.Abs(h2 - 900) < 1e-6) ||
                  (Math.Abs(w2 - 900) < 1e-6 && Math.Abs(h2 - 300) < 1e-6),
                  w2.ToString("F0") + " x " + h2.ToString("F0"));
            Check("落位尺寸与 RotationDeg 对得上",
                  (p0.RotationDeg == 90) == (Math.Abs(w2 - tall.Height) < 1e-6),
                  "rot " + p0.RotationDeg);

            Console.WriteLine("    " + withMark.Sheets.Count + " 张；余料 " +
                              (s0.FreeArea / 1e6).ToString("F2") + " m²");
        }

        // ------------------------------------------------------------------
        // 末板靠左压实：右侧留一条贯穿全高的整条余料
        // ------------------------------------------------------------------
        private static void TestLastSheetStrip()
        {
            Console.WriteLine("\n-- 末板靠左压实 --");

            // 一张板只装三件小料。散布着放，右侧余料会被切成几块互不相连的短缝；
            // 靠左堆成一列后，右边是一条 800mm 宽、贯穿全高的整条料，
            // 车间可以直接留着下个活用。
            var job = new NestJob { BatchId = "STRIP", Unit = "mm" };
            job.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            job.Settings.SpacingMm = 0;
            job.Settings.MarginMm = 5;
            job.Settings.AllowRotate90 = false;
            job.Settings.RotateKeywords = new List<string>();

            void AddPart(string id, double w, double h)
            {
                var p = new PartType
                {
                    Id = id, BlockName = id, Width = w, Height = h,
                    Quantity = 1, NetArea = w * h
                };
                p.Outer = Rect(0, 0, w, h);
                job.Parts.Add(p);
            }
            AddPart("A", 400, 900);
            AddPart("B", 300, 700);
            AddPart("C", 250, 500);

            NestResult r = NestEngine.Solve(job);
            Check("压实：排样无错误", r.Error == null, r.Error ?? "");

            SheetResult s = r.Sheets[0];
            double maxX = 0, maxY = 0;
            foreach (Placement p in s.Items)
            {
                if (p.X + p.BoxW > maxX) maxX = p.X + p.BoxW;
                if (p.Y + p.BoxH > maxY) maxY = p.Y + p.BoxH;
            }

            Check("压实：三件靠左堆成一列", maxX <= 411, "右边界 " + maxX.ToString("F0"));
            Check("压实：右侧整条余料 ≥ 板宽六成", s.RightStripWidth >= 1220 * 0.6,
                  s.RightStripWidth.ToString("F0") + " mm");
            Check("压实：余料宽度 = 板宽 − 留边 − 最右边界",
                  Math.Abs(s.RightStripWidth - (1220 - 5 - maxX)) < 1e-6,
                  s.RightStripWidth.ToString("F2"));

            bool told = false;
            foreach (string w in r.Warnings)
                if (w.Contains("整条余料")) { told = true; break; }
            Check("压实：整条余料被点名", told, r.Warnings.Count + " 条提示");

            // 压实只改摆法：几何必须仍然合法（不重叠、不越界、不侵留边）
            VerifyGeometry(job, r, "压实");

            // 多张板时只动最后一张。前几张已经排满，动它们等于偷偷换了一个解；
            // 而且真正能腾出整条余料的只有那张没排满的末板。
            var multi = new NestJob { BatchId = "STRIP2", Unit = "mm" };
            multi.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            multi.Settings.SpacingMm = 0;
            multi.Settings.MarginMm = 5;
            multi.Settings.AllowRotate90 = false;
            multi.Settings.RotateKeywords = new List<string>();

            var sq = new PartType
            {
                Id = "Q", BlockName = "方板", Width = 600, Height = 600,
                Quantity = 12, NetArea = 600 * 600
            };
            sq.Outer = Rect(0, 0, 600, 600);
            multi.Parts.Add(sq);

            NestResult m = NestEngine.Solve(multi);
            Check("多板：12 件 600x600 排成 2 张", m.Sheets.Count == 2,
                  m.Sheets.Count + " 张，件数 " +
                  string.Join("+", m.Sheets.ConvertAll(x => x.Items.Count)));
            Check("多板：前面一张仍是 8 件（没被重排）", m.Sheets[0].Items.Count == 8,
                  m.Sheets[0].Items.Count + " 件");
            Check("多板：末板 4 件改成一列，右侧余料 ≥ 600",
                  m.Sheets[1].RightStripWidth >= 600,
                  m.Sheets[1].RightStripWidth.ToString("F0") + " mm");
            VerifyGeometry(multi, m, "多板压实");

            Console.WriteLine("    单板占用 " + maxX.ToString("F0") + "×" + maxY.ToString("F0") +
                              "，右侧整条余料 " + s.RightStripWidth.ToString("F0") + " mm；" +
                              "多板末板余料条 " + m.Sheets[1].RightStripWidth.ToString("F0") + " mm");
        }

        // ------------------------------------------------------------------
        // 层式（货架）装箱：一批高度相近的封板，必须能排到人工排版的水准
        // ------------------------------------------------------------------
        private static void TestShelfPacking()
        {
            Console.WriteLine("\n-- 层式装箱 --");

            // 现场那批 29 件封板（取自 排版对比.dxf）：高度 703~821 挤在一档，
            // 自由矩形装箱会裂出一堆一件都放不进去的窄缝 —— 实测 4 张；
            // 人工分层拼宽是 3 张。层式路线必须追平 3 张。
            var job = new NestJob { BatchId = "SHELF", Unit = "mm" };
            job.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            job.Settings.SpacingMm = 0;
            job.Settings.MarginMm = 5;
            job.Settings.AllowRotate90 = false;
            job.Settings.SheetPreferLarge = true;
            job.Settings.RotateKeywords = new List<string>();

            void Add(string id, double w, double h, int qty)
            {
                var p = new PartType
                {
                    Id = id, BlockName = id, Width = w, Height = h,
                    Quantity = qty, NetArea = w * h
                };
                p.Outer = Rect(0, 0, w, h);
                job.Parts.Add(p);
            }
            Add("A", 563.0, 761.0, 4);
            Add("B", 565.0, 723.0, 2);
            Add("C", 547.0, 703.0, 1);
            Add("D", 334.0, 821.0, 8);
            Add("E", 296.0, 748.0, 4);
            Add("F", 278.0, 728.0, 2);
            Add("G", 244.0, 811.0, 8);

            NestResult r = NestEngine.Solve(job);
            Check("层式：29 件排成 3 张（人工水准）", r.Sheets.Count == 3, r.Sheets.Count + " 张");
            Check("层式：利用率不低于 88%", r.TotalUtilization >= 0.88,
                  r.TotalUtilization.ToString("P1"));
            Check("层式：29 件全部落位", CountPlaced(r) == 29, CountPlaced(r) + "/29 件");

            int minPerSheet = int.MaxValue;
            foreach (SheetResult s in r.Sheets)
                if (s.Items.Count < minPerSheet) minPerSheet = s.Items.Count;
            Check("层式：每张板至少 7 件（分层生效，不是散放）", minPerSheet >= 7,
                  minPerSheet + " 件/张");

            VerifyGeometry(job, r, "层式");

            // 高度差得远的一批（2430 的长条 + 141 的横条）：层式分层不适用，
            // 但不能因此排不出来 —— 这条路线只是候选，不合适就由自由矩形接手
            var mixed = new NestJob { BatchId = "MIXED", Unit = "mm" };
            mixed.Sheets.Add(new SheetSpec { Name = "1220x2440", Width = 1220, Height = 2440 });
            mixed.Settings.SpacingMm = 0;
            mixed.Settings.MarginMm = 5;
            mixed.Settings.AllowRotate90 = false;
            mixed.Settings.RotateKeywords = new List<string>();

            var longBar = new PartType
            {
                Id = "L", BlockName = "长条", Width = 111, Height = 2430,
                Quantity = 4, NetArea = 111 * 2430
            };
            longBar.Outer = Rect(0, 0, 111, 2430);
            mixed.Parts.Add(longBar);

            var plate = new PartType
            {
                Id = "P", BlockName = "横板", Width = 1100, Height = 141,
                Quantity = 2, NetArea = 1100 * 141
            };
            plate.Outer = Rect(0, 0, 1100, 141);
            mixed.Parts.Add(plate);

            NestResult m = NestEngine.Solve(mixed);
            Check("层式：高矮悬殊的料也能排（由自由矩形接手）", m.Error == null && CountPlaced(m) == 6,
                  (m.Error ?? CountPlaced(m) + "/6 件"));
            VerifyGeometry(mixed, m, "层式混合");

            Console.WriteLine("    29 件封板 → " + r.Sheets.Count + " 张，" + r.TotalUtilization.ToString("P1") +
                              "，件数 " + string.Join("+", r.Sheets.ConvertAll(s => s.Items.Count)));
        }

        private static void TestPanelSettings()
        {
            Console.WriteLine("\n-- 面板参数持久化 --");

            PanelSettings def = PanelSettings.CreateDefault();
            Check("默认三种板材规格", def.Sheets.Count == 3,
                  string.Join(" / ", def.Sheets.ConvertAll(s => s.Name)));
            Check("默认含 1220x2250",
                  def.Sheets.Exists(s => Math.Abs(s.W - 1220) < 1e-9 && Math.Abs(s.H - 2250) < 1e-9), "");
            Check("默认间距为 0", Math.Abs(def.SpacingMm) < 1e-12, def.SpacingMm.ToString());
            Check("默认不勾选旋转", !def.AllowRotate90, def.AllowRotate90 ? "true（应 false）" : "");
            Check("默认大板优先", def.SheetPreferLarge, def.SheetPreferLarge ? "" : "false（应 true）");

            string dir = Path.Combine(Path.GetTempPath(), "nest-settings-test-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "panel-settings.json");
            try
            {
                Check("配置文件不存在时返回 null", PanelSettings.TryLoadFrom(file) == null, "");

                var custom = new PanelSettings
                {
                    SpacingMm = 0,          // 0 必须能存回来，不能被当成"未设置"
                    MarginMm = 12.5,
                    AllowRotate90 = false,
                    FollowText = true,
                    SheetPreferLarge = false,   // 关掉也要能原样存回来
                    Keywords = "铰包边、中横板"
                };
                custom.Sheets.Add(new PanelSheetRow { Use = true, Name = "1220x2250", W = 1220, H = 2250 });
                custom.Sheets.Add(new PanelSheetRow { Use = false, Name = "停用规格", W = 900, H = 1800 });

                Check("保存成功", custom.SaveTo(file), PanelSettings.LastError ?? "");

                PanelSettings back = PanelSettings.TryLoadFrom(file);
                Check("读取成功", back != null, PanelSettings.LastError ?? "");
                if (back != null)
                {
                    Check("往返：间距 0 保持不变", Math.Abs(back.SpacingMm) < 1e-12, back.SpacingMm.ToString());
                    Check("往返：留边 12.5", Math.Abs(back.MarginMm - 12.5) < 1e-9, back.MarginMm.ToString());
                    Check("往返：旋转开关保持 false", !back.AllowRotate90, "");
                    Check("往返：大板优先开关保持 false", !back.SheetPreferLarge, "");
                    Check("往返：板材条目数", back.Sheets.Count == 2, back.Sheets.Count + " 条");
                    Check("往返：未勾选状态保留",
                          back.Sheets.Count == 2 && !back.Sheets[1].Use,
                          back.Sheets.Count == 2 ? back.Sheets[1].Use.ToString() : "-");
                    Check("往返：中文关键字不乱码", back.Keywords == "铰包边、中横板", back.Keywords ?? "");
                }

                // 损坏文件必须退化成默认值，而不是抛异常把面板干掉
                File.WriteAllText(file, "{ 这不是合法 JSON");
                Check("损坏文件返回 null 而不是抛异常", PanelSettings.TryLoadFrom(file) == null, "");
                Check("损坏文件记录了原因", !string.IsNullOrEmpty(PanelSettings.LastError), PanelSettings.LastError ?? "");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
