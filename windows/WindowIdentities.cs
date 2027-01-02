using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

// Slot numbers locate records. A window must match a saved identity before a record can move it.
internal sealed class WindowIdentities : IDisposable
{
    readonly RegistryKey records, aliases;
    readonly HMACSHA256 hash;
    readonly Dictionary<string,List<string>> titles=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);

    internal WindowIdentities(RegistryKey records)
    {
        this.records=records;
        aliases=records.CreateSubKey("Window identities");
        var salt=aliases.GetValue("") as byte[];
        if(salt==null){salt=new byte[32];using(var random=RandomNumberGenerator.Create())random.GetBytes(salt);aliases.SetValue("",salt);}
        hash=new HMACSHA256(salt);
        foreach(string slot in records.GetValueNames())
            titles[slot]=new List<string>((aliases.GetValue(slot) as string[]) ?? new string[0]);
    }

    string Fingerprint(string title)
    {
        return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(title.Trim())));
    }
    internal string Match(string prefix,string title,IEnumerable<string> occupied)
    {
        var signature=Fingerprint(title);
        var matches=titles.Where(pair=>pair.Key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && pair.Value.Contains(signature)).Select(pair=>pair.Key).Take(2).ToArray();
        // Identical titles in different saved windows provide no reliable routing information.
        return matches.Length==1 && !occupied.Contains(matches[0]) ? matches[0] : null;
    }
    internal string Adopt(string prefix,string title,IEnumerable<string> occupied)
    {
        var used=new HashSet<string>(occupied);
        string matched=Match(prefix,title,used);
        if(matched!=null)return matched;
        string signature=Fingerprint(title);
        var ambiguous=titles.FirstOrDefault(p=>p.Key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && p.Value.Contains(signature) && !used.Contains(p.Key));
        if(ambiguous.Key!=null)return ambiguous.Key;
        // Legacy records can be adopted in place, but must never move a window by enumeration order.
        var legacy=titles.FirstOrDefault(p=>p.Key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && p.Value.Count==0 && !used.Contains(p.Key));
        if(legacy.Key!=null)return legacy.Key;
        int number=0;
        while(titles.ContainsKey(prefix+number) || used.Contains(prefix+number))number++;
        var slot=prefix+number;
        titles[slot]=new List<string>();
        return slot;
    }
    internal void Remember(string slot,string title)
    {
        var values=titles[slot];
        var signature=Fingerprint(title);
        if(values.Count>0 && values[0]==signature)return;
        values.Remove(signature);values.Insert(0,signature);
        if(values.Count>12)values.RemoveAt(values.Count-1);
        aliases.SetValue(slot,values.ToArray(),RegistryValueKind.MultiString);
    }
    public void Dispose(){hash.Dispose();aliases.Dispose();}
}
