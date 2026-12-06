using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    internal sealed class DiagnosticBudget
    {
        // Match the six complete animation runs retained by the bowgun sampler.
        internal const int Samples = 6;
        private readonly string stream;
        private readonly Action<string> report;
        private readonly HashSet<string> seen = new();
        private int used;

        internal DiagnosticBudget(string stream, Action<string> report)
        { this.stream = stream; this.report = report; }

        internal bool Take(string key = null)
        {
            lock (seen)
            {
                if (used == Samples || (key != null && !seen.Add(key))) return false;
                if (++used == Samples) report("[diagnostic-limit] stream=" + stream + "; samples=" + used + "; limit=" + Samples);
                return true;
            }
        }
    }
}
