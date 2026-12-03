using System;
using System.IO;
using System.Reflection;
using Autodesk.AutoCAD.Runtime;

namespace Nesting.AutoCAD
{
    /// <summary>
    /// 插件入口。目前只做一件事：把插件目录挂到程序集解析链上。
    ///
    /// 为什么需要：
    ///   net48 版（AutoCAD 2022 及更早）依赖 System.Text.Json 及其一串 netstandard 垫片
    ///   （System.Memory、System.Buffers、System.Runtime.CompilerServices.Unsafe ...）。
    ///   .NET Framework 的程序集探测只认 GAC 和宿主 exe 目录（acad.exe），
    ///   不会自动看插件自己的文件夹，缺一个就抛 FileNotFoundException，
    ///   NETLOAD 表现为"无法加载程序集"。
    ///   这里在 Initialize（NETLOAD 之后、任何命令之前）接管解析，从 dll 所在目录补齐。
    /// </summary>
    public sealed class PluginEntry : IExtensionApplication
    {
        private static readonly object Gate = new object();
        private static bool _hooked;

        public void Initialize()
        {
            Hook();
        }

        public void Terminate()
        {
            // 不需要反注册：进程退出即结束，反注册反而可能在 Shutdown 阶段引发竞态
        }

        private static void Hook()
        {
            lock (Gate)
            {
                if (_hooked) return;
                AppDomain.CurrentDomain.AssemblyResolve += ResolveFromPluginFolder;
                _hooked = true;
            }
        }

        /// <summary>
        /// 只处理"插件目录里确实有同名 dll"的请求。
        /// AutoCAD 自家的 acmgd / acdbmgd / accoremgd / AdWindows 一律不碰，
        /// 它们必须由宿主提供，否则会加载出第二份类型系统，症状是 InvalidCastException。
        /// </summary>
        private static Assembly ResolveFromPluginFolder(object sender, ResolveEventArgs args)
        {
            try
            {
                string name = new AssemblyName(args.Name).Name;
                if (string.IsNullOrEmpty(name)) return null;
                if (IsHostAssembly(name)) return null;

                string dir = Path.GetDirectoryName(typeof(PluginEntry).Assembly.Location);
                if (string.IsNullOrEmpty(dir)) return null;

                string candidate = Path.Combine(dir, name + ".dll");
                if (!File.Exists(candidate)) return null;

                return Assembly.LoadFrom(candidate);
            }
            catch
            {
                // 解析失败就让 CLR 走它自己的流程，抛出它原本要抛的异常
                return null;
            }
        }

        private static bool IsHostAssembly(string name)
        {
            return string.Equals(name, "acmgd", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "acdbmgd", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "accoremgd", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "AdWindows", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "AcCui", StringComparison.OrdinalIgnoreCase);
        }
    }
}
