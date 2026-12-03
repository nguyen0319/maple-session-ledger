using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

internal static class Percent
{
    // Hundredths of one percent. Use an explicitly selected percent field.
    public static long? Parse(string s)
    {
        var m = Regex.Match(s.Trim(), @"^[\[(]?\s*(\d{1,3}(?:[.,]\d{1,2})?)\s*%?\s*[\])]?$");
        decimal p;
        return m.Success &&
               decimal.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                                CultureInfo.InvariantCulture, out p) &&
               p <= 100
            ? (long ?)(p * 100): null;
    }
}

internal sealed class MapVisit
{
    public string name, utc;
    public double seconds;
    public long exp, mesosGain, mesosSpent, hp, mp, hpLost, hpRestored, mpSpent, mpRestored, kills, drops;
    public double peak;
    readonly Queue<KeyValuePair<double, long>> window = new Queue<KeyValuePair<double, long>>();
    public void Add(Reading a, Reading b)
    {
        double dt = b.seconds - a.seconds;
        if (dt <= 0 || dt > 5)
        {
            window.Clear();
            return;
        }
        seconds += dt;
        exp += b.expGain - a.expGain;
        mesosGain += b.mesosGain - a.mesosGain;
        mesosSpent += b.mesosSpent - a.mesosSpent;
        hp += b.hpUsed - a.hpUsed;
        mp += b.mpUsed - a.mpUsed;
        hpLost += b.hpLost - a.hpLost;
        hpRestored += b.hpRestored - a.hpRestored;
        mpSpent += b.mpSpent - a.mpSpent;
        mpRestored += b.mpRestored - a.mpRestored;
        kills += b.kills - a.kills;
        drops += b.itemDrops - a.itemDrops;
        window.Enqueue(new KeyValuePair<double, long>(seconds, exp));
        while (window.Count > 1 && seconds - window.Peek().Key > 60)
            window.Dequeue();
        double span = seconds - window.Peek().Key;
        if (span >= 55)
            peak = Math.Max(peak, 60 * (exp - window.Peek().Value) / span);
    }
}

internal sealed class ResourceMetric
{
    public long? Current, Maximum;
    public long Lost, Restored;
    string pending;

    public void Update(string raw, bool rebase)
    {
        long current, maximum;
        if (!ResourceValue.TryParse(raw, out current, out maximum))
        {
            pending = null;
            return;
        }
        string key = current.ToString(CultureInfo.InvariantCulture) + "/" +
                     maximum.ToString(CultureInfo.InvariantCulture);
        if (pending != key)
        {
            pending = key;
            return;
        }
        if (Current.HasValue && !rebase && Maximum == maximum)
        {
            if (current < Current.Value)
                Lost += Current.Value - current;
            else if (current > Current.Value)
                Restored += current - Current.Value;
        }
        Current = current;
        Maximum = maximum;
    }

    public void Break()
    {
        Current = Maximum = null;
        pending = null;
    }
}

internal static class ResourceValue
{
    static readonly Regex Pattern = new Regex(@"^\s*([0-9][0-9,]*)\s*/\s*([0-9][0-9,]*)\s*$");
    public static bool TryParse(string raw, out long current, out long maximum)
    {
        current = maximum = 0;
        var m = Pattern.Match(raw ?? "");
        return m.Success &&
               long.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture,
                             out current) &&
               long.TryParse(m.Groups[2].Value.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture,
                             out maximum) && maximum > 0 && current <= maximum;
    }
}
