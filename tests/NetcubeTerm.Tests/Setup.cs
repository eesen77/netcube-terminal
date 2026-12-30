using System;
using System.Runtime.CompilerServices;
using System.Threading;

internal static class Setup
{
    /// <summary>Tests block pool threads while their fake servers wait for one; on a computer with few cores the pool grows too slowly for that.</summary>
    [ModuleInitializer]
    internal static void MorePoolThreads() { ThreadPool.GetMinThreads(out _, out var io); ThreadPool.SetMinThreads(64, Math.Max(io, 64)); }
}

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Method)] internal sealed class ModuleInitializerAttribute : Attribute { }
}
