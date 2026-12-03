using System;
using System.Collections.Generic;

namespace Arsenal
{
    public sealed partial class ArsenalMod
    {
        private static readonly Dictionary<string, (int Count, long Last)> Errors = new();
        private static void ResetErrorBudget() { lock (Errors) Errors.Clear(); }

        internal static void Error(string stage, Exception e)
        {
            lock (Errors)
            {
                long now = Environment.TickCount64;
                if (!Errors.TryGetValue(stage, out var prior))
                {
                    Errors[stage] = (0, now);
                    Write("ERROR[" + stage + "] generation=" + _generation + " " + e);
                }
                else if (now - prior.Last >= 10000)
                {
                    Errors[stage] = (0, now);
                    Write("ERROR[" + stage + "] generation=" + _generation + " repeats=" + (prior.Count + 1));
                }
                else Errors[stage] = (prior.Count + 1, prior.Last);
            }
        }

    }
}
