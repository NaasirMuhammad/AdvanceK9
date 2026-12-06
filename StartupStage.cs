using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Rage;

namespace AdvancedK9
{
    // Run only on the owning game fiber. Native/UI work must stay on that fiber.
    internal static class StartupStage
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static T Run<T>(string name, Func<T> action)
        {
            GameFiber.Yield();
            var timer = Stopwatch.StartNew();
            try { return action(); }
            finally
            {
                timer.Stop();
                Game.LogTrivial("AdvancedK9 startup: " + name + " took " + timer.ElapsedMilliseconds + " ms.");
            }
        }

        public static void Run(string name, Action action)
        {
            Run(name, () => { action(); return true; });
        }
    }
}
