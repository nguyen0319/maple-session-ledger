using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class Data
{
    internal static readonly string Root =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MapleSessionLedger");
    internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    internal static readonly string[] Fields = { "Map",        "Level",          "EXP",
                                                 "EXP %",      "Mesos",          "HP",
                                                 "MP",         "HP potions",     "MP potions",
                                                 "Quest stage", "Loot feed",     "Shop item",
                                                 "Shop price", "Inventory item", "Monster scan area" };
    internal static void Append(string path, object row)
    {
        File.AppendAllText(path, Json.Serialize(row) + Environment.NewLine, new System.Text.UTF8Encoding(false));
    }
    internal static long? Number(string raw)
    {
        // Only a standalone balance is accepted. An optional percent in brackets is ignored.
        var m = Regex.Match(raw.Trim(),
                            @"^([0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\s*[\[(]\s*[0-9]+(?:\.[0-9]+)?\s*%\s*[\])])?$");
        long value;
        return m.Success && long.TryParse(m.Groups[1].Value.Replace(",",""),out value) ? value : (long?)null;
    }
}
internal class Metric
{
    public long? Last;
    public long Gain, Spent;
    string pending;
    public bool Update(string raw, bool rebase)
    {
        long? v = Data.Number(raw);
        if (!v.HasValue)
        {
            pending = null;
            return false;
        }
        string key = v.Value.ToString(CultureInfo.InvariantCulture);
        if (pending != key)
        {
            pending = key;
            return false;
        }
        if (Last.HasValue && !rebase)
        {
            if (v.Value > Last.Value)
                Gain += v.Value - Last.Value;
            else
                Spent += Last.Value - v.Value;
        }
        Last = v;
        return true;
    }
    public void Break()
    {
        Last = null;
        pending = null;
    }
}
internal class Reading
{
    public string utc, map, stage;
    public double seconds;
    public long percentGain;
    public long? percentNow;
    public long expGain, mesosGain, mesosSpent, mesosNet, hpUsed, mpUsed;
    public long hpLost, hpRestored, mpSpent, mpRestored, kills, itemDrops;
    public Dictionary<string, string> raw;
}
