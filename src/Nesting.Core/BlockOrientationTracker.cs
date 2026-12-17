using System;
using System.Collections.Generic;

namespace Nesting.Core
{
    /// <summary>
    /// 块「已经被转过多少度」的账本（相对上一次提取时的朝向）。
    ///
    /// 为什么要有这个账本：
    ///   排样结果里的 Placement.RotationDeg 是**绝对朝向**（0 / 90，相对提取时的几何），
    ///   而写回图纸只有 TransformBy 这一种手段 —— 每次都是「在当前图形上再转一个角」。
    ///   于是"换方案再应用一次"时，上一次转过的 90° 还留在块上：
    ///   新方案写 0° → 没转 → 块还是横的；新方案又写 90° → 再转 90° 变成 180°。
    ///   两种都会让块的实际占位和算法以为的（BoxW × BoxH）对不上，表现为部分料件重叠。
    ///
    /// 解法：把"上一次已经转到多少度"记下来，这次只补差值（90 → 0 就是补 -90°）。
    /// 重新提取（新一轮排样的基准几何）时调用 Rebase 清零，因为新结果的 0° 就是当前朝向。
    ///
    /// 只记账不用矩阵：旋转后都会重新按包围盒左下角锚定到目标位，
    /// 位置每次都是绝对落位，不需要累计平移；未知块（比如跨会话直接 NESTAPPLY 老结果）
    /// 按"已转 0°"处理，退回旧行为。
    /// </summary>
    public sealed class BlockOrientationTracker
    {
        private readonly Dictionary<string, double> _applied =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 新一轮提取：这个块此刻的朝向就是以后 0° 的基准。
        /// 提取成功后对每个块调用（提取会重读当前几何，之前转过的角度一并被吸收）。
        /// </summary>
        public void Rebase(string handle)
        {
            if (string.IsNullOrEmpty(handle)) return;
            _applied[handle] = 0;
        }

        /// <summary>当前这个块相对基准已经转过的角度（度，[0,360)）；没记过账按 0。</summary>
        public double AppliedDeg(string handle)
        {
            double deg;
            if (!string.IsNullOrEmpty(handle) && _applied.TryGetValue(handle, out deg)) return deg;
            return 0;
        }

        /// <summary>
        /// 要把块从"已转 AppliedDeg"变成"绝对朝向 desiredDeg"，这一次还得转多少度。
        /// 返回 (-180, 180]，这样 90 → 0 是 -90° 而不是 270°，文字不会被多绕半圈。
        /// 只算不记，写回成功后再调 Commit。
        /// </summary>
        public double DeltaDeg(string handle, double desiredDeg)
        {
            return ShortestDelta(AppliedDeg(handle), desiredDeg);
        }

        /// <summary>写回成功后记账：这个块现在处在 desiredDeg 朝向。</summary>
        public void Commit(string handle, double desiredDeg)
        {
            if (string.IsNullOrEmpty(handle)) return;
            _applied[handle] = NormalizeDeg(desiredDeg);
        }

        /// <summary>记过账的块数（排查/测试用）</summary>
        public int Count { get { return _applied.Count; } }

        /// <summary>角度归一到 [0, 360)</summary>
        public static double NormalizeDeg(double deg)
        {
            double d = deg % 360.0;
            if (d < 0) d += 360.0;
            // -1e-12 % 360 + 360 = 360，浮点误差下会留下 360 而不是 0
            if (d >= 360.0 - 1e-9) d = 0;
            return d;
        }

        /// <summary>从 fromDeg 转到 toDeg 的最短有向角，范围 (-180, 180]</summary>
        public static double ShortestDelta(double fromDeg, double toDeg)
        {
            double d = NormalizeDeg(toDeg - fromDeg);
            if (d > 180.0) d -= 360.0;
            return d;
        }
    }
}
