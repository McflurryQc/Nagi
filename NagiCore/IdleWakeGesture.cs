using System;
using System.Collections.Generic;

namespace Nagi.Core
{
    internal sealed class IdleWakeGesture<T>
    {
        private readonly HashSet<T> held = new HashSet<T>();

        public bool AnyHeld => held.Count != 0;

        public bool Take(T value, bool down, Func<bool> wake)
        {
            if (!down) return held.Remove(value);
            if (held.Contains(value)) return true;
            if (wake?.Invoke() != true) return false;

            held.Add(value);
            return true;
        }

        public void Clear() => held.Clear();
    }
}
