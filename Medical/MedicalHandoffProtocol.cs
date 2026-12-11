using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AdvancedK9.Medical
{
    internal static class MedicalHandoffProtocol
    {
        internal static readonly string DirectoryPath=Path.Combine("Plugins","LSPDFR","AdvancedK9","MedicalHandoff");
        internal static string Key(int handle,uint model,long address)=>handle+"-"+model+"-"+address;
        internal static Dictionary<string,string> Read(string path)=>File.ReadAllLines(path)
            .Select(s=>new{s,index=s.IndexOf('=')}).Where(x=>x.index>0)
            .ToDictionary(x=>x.s.Substring(0,x.index),x=>x.s.Substring(x.index+1),StringComparer.OrdinalIgnoreCase);
        internal static string Value(IDictionary<string,string> data,string key)=>data.TryGetValue(key,out var value)?value:"";
        internal static bool Fresh(IDictionary<string,string> data,DateTime now)
        {
            long ticks;if(!long.TryParse(Value(data,"UtcTicks"),out ticks)||ticks<=0||ticks>DateTime.MaxValue.Ticks)return false;
            double age=(now-new DateTime(ticks,DateTimeKind.Utc)).TotalSeconds;return age>=-2&&age<=15;
        }
        internal static void Write(string path,IEnumerable<string> lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+".tmp";File.WriteAllLines(temp,lines);File.Copy(temp,path,true);File.Delete(temp);
        }
    }
}
