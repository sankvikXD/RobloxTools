namespace RobloxTools;

// Process identity includes start time so a reused PID never inherits history.
internal sealed class TrimTracker
{
    internal sealed class State
    {
        public int HighReadings;
        public bool Excluded;
        public long OverrideBytes;
        public string Hold = "";
        public long LastSeen;
        public long ReadyAt;
        public long? LastBytes;
        public int QuickReturns;
        public bool AutoPaused => Failure != null || QuickReturns >= 2;
        public long? LastAttempt;
        public string? Failure;
        public int Count;
        public bool Automatic;
        public long LastSuccess;
        public long Before;
        public long? After, Minute;
        public bool MinuteExpired;

        public int SecondsLeft(long now,int interval) => LastAttempt is long time ?
            (int)Math.Max(0,(time+interval*1000L-now+999)/1000) : 0;

        public int AutoSecondsLeft(long now,int interval) =>
            Math.Max((int)Math.Max(0,(ReadyAt-now+999)/1000),SecondsLeft(now,QuickReturns>0 ? interval*2 : interval));
    }

    readonly Dictionary<(int,long),State> states = [];
    long nextGlobal;
    internal int Cooldown { get; set; } = 120;
    internal long Threshold { get; private set; }
    internal int PressurePercent { get; set; }
    internal long Limit(ProcessReading row) => Get(row) is { OverrideBytes: >0 } s ? s.OverrideBytes : Threshold;

    internal State? Get(ProcessReading row) => states.GetValueOrDefault(row.Key);

    internal void Configure(long threshold)
    {
        Threshold = threshold;
        foreach (var state in states.Values)
        {
            state.HighReadings = 0;
            state.Failure = null;
            state.QuickReturns = 0;
        }
    }

    internal ProcessReading? Observe(ResourceSample sample)
    {
        ProcessReading? next = null;
        foreach (var row in sample.Rows.Where(r=>r.Player))
        {
            long now = sample.Time;
            if (!states.TryGetValue(row.Key,out var state))
                states[row.Key] = state = new() { ReadyAt=now+60000 };
            if (state.Count > 0 && !state.Minute.HasValue && !state.MinuteExpired)
            {
                long age = now-state.LastSuccess;
                if (age > 65000) state.MinuteExpired = true;
                else if (age >= 60000 && row.Bytes is long current)
                {
                    state.Minute = current;
                    // A large immediate drop can vanish as Player touches the pages again.
                    if (state.Automatic && Threshold > 0)
                        state.QuickReturns = current >= state.Before*0.9 ? state.QuickReturns+1 : 0;
                }
            }
            if (now-state.LastSeen > 5000 || now<=state.LastSeen) state.HighReadings = 0;
            else if (row.Bytes - state.LastBytes >= 128L*1024*1024)
                state.ReadyAt = Math.Max(state.ReadyAt,now+15000);
            state.LastBytes = row.Bytes;
            state.LastSeen = now;
            state.Hold = state.Excluded ? "Excluded" : row.Foreground ? "Active window" :
                PressurePercent>0 && !(sample.MemoryPercent >= PressurePercent) ? "Low pressure" : "";
            if (Threshold == 0 || state.AutoPaused || state.Hold.Length>0 || row.Bytes == null || row.Bytes < Limit(row) ||
                state.AutoSecondsLeft(now,Cooldown) > 0)
            {
                state.HighReadings = 0;
                continue;
            }
            if (++state.HighReadings >= 3 && now >= nextGlobal && (next == null || row.Bytes > next.Bytes)) next = row;
        }
        foreach (var key in states.Where(p=>sample.Time-p.Value.LastSeen>3600000).Select(p=>p.Key).ToArray())
            states.Remove(key);
        return next;
    }

    internal void Complete(ProcessReading row,long now,TrimResult result,bool automatic)
    {
        if (Get(row) is not { } state) return;
        state.HighReadings = 0;
        if (result.Skipped) return;
        state.LastAttempt = now;
        state.Failure = result.Before.HasValue ? null : result.Message;
        if (result.Before is not long before) return;
        nextGlobal = now+12000;
        if (!automatic) state.QuickReturns = 0;
        state.Count++;
        state.Automatic = automatic;
        state.LastSuccess = now;
        state.Before = before;
        state.After = result.After;
        state.Minute = null;
        state.MinuteExpired = false;
    }
}
