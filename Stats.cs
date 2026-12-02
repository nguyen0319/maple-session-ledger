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
    public long exp, mesos, hp, mp;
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
        mesos += b.mesosNet - a.mesosNet;
        hp += b.hpUsed - a.hpUsed;
        mp += b.mpUsed - a.mpUsed;
        window.Enqueue(new KeyValuePair<double, long>(seconds, exp));
        while (window.Count > 1 && seconds - window.Peek().Key > 60)
            window.Dequeue();
        double span = seconds - window.Peek().Key;
        if (span >= 55)
            peak = Math.Max(peak, 60 * (exp - window.Peek().Value) / span);
    }
}
