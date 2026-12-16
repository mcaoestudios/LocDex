using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LocDex;

internal sealed record PcSetup(string Cpu,string[] Gpus,string? Sensors)
{
    static string Config=>Path.Combine(AppContext.BaseDirectory,"LocDex.pc.txt");
    internal static string? MemoryPath()
    {
        if(!File.Exists(Config))return null;
        var path=File.ReadLines(Config).FirstOrDefault();
        if(!Local(path))throw new IOException("Repair LocDex to choose a valid local memory folder.");
        return path;
    }
    internal static bool Local(string? path)=>path is {Length:>=3} && char.IsAsciiLetter(path[0]) && path[1]==':' &&
        Path.IsPathFullyQualified(path) && new DriveInfo(path[..3]).DriveType==DriveType.Fixed;

    internal static string Description()
    {
        try {if(File.Exists(Config))return string.Join("\n",File.ReadLines(Config).Skip(1));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        return "Open the monitor to detect hardware. Missing readings appear as —.";
    }

    internal static int Configure(string folder)
    {
        try
        {
            if(!Local(folder))return 2;
            string path=Path.GetFullPath(folder);
            Directory.CreateDirectory(path);
            using(var probe=new FileStream(Path.Combine(path,Path.GetRandomFileName()),FileMode.CreateNew,
                FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
            var pc=Detect();
            string temp=Config+"."+Guid.NewGuid().ToString("N");
            using(var output=new StreamWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write),new System.Text.UTF8Encoding(true)))
            {
                output.WriteLine(path);
                output.WriteLine(pc.Cpu);
                foreach(string name in pc.Gpus)output.WriteLine(name);
                var missing=RuntimeChecks.Detect().Missing(WhisperInput.PlatformSupported);
                if(missing!="")output.WriteLine("Missing: "+missing+". See Settings > System status.");
                output.WriteLine(GitClient.Find()!=null?"Git detected.":"Git not found. Get Git for Windows in Settings > Git.");
                output.WriteLine(MonitorReader.CheckSensors(pc).GetAwaiter().GetResult());
                output.WriteLine("The monitor checks again when opened. Unavailable readings appear as —.");
            }
            File.Move(temp,Config,true);
            return 0;
        }
        catch(Exception){return 1;}
    }

    // Use only providers already available on this PC. No service or driver installation.
    internal static bool Query(string space,string query,Action<dynamic> read)
    {
        dynamic? locator=null,service=null,rows=null;
        try
        {
            locator=Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator")!);
            service=locator!.ConnectServer(".", @"root\"+space);
            rows=service.ExecQuery(query);
            int count=rows.Count;
            for(int i=0;i<count;i++){
                dynamic row=rows.ItemIndex(i);
                try{read(row);}finally{Marshal.ReleaseComObject((object)row);}
            }
            return true;
        }
        catch(Exception){return false;}
        finally{foreach(object? item in new object?[]{rows,service,locator})if(item!=null && Marshal.IsComObject(item))Marshal.ReleaseComObject(item);}
    }

    internal static PcSetup Detect()
    {
        string cpu="CPU";
        try
        {
            cpu=(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",null) as string)?.Trim()??cpu;
        }
        catch(Exception){}
        var names=new List<string>();
        Query("cimv2","SELECT ConfigManagerErrorCode,Name FROM Win32_VideoController",row=>{if((int)row.Properties_.Item("ConfigManagerErrorCode").Value==0)names.Add((string)row.Properties_.Item("Name").Value);});
        var sensors=new[]{"LibreHardwareMonitor","OpenHardwareMonitor"}.FirstOrDefault(space=>Query(space,"SELECT Name FROM Sensor",_=>{}));
        return new(cpu,names.ToArray(),sensors);
    }

    internal record Reading(string Parent,string Name,string Kind,double Value);
    internal record Snapshot(double? Cpu=null,string? Device=null,double? Load=null,double? Temp=null);
    internal Snapshot Read()
    {
        if(Sensors==null)return new();
        List<Reading> samples=[];
        Dictionary<string,string> names=[];
        Query(Sensors,"SELECT Identifier,Name FROM Hardware",row=>names[(string)row.Properties_.Item("Identifier").Value]=(string)row.Properties_.Item("Name").Value);
        Query(Sensors,"SELECT Parent,Name,SensorType,Value FROM Sensor WHERE SensorType='Temperature' OR SensorType='Load'",row=>{
            if(row.Properties_.Item("Value").Value!=null)samples.Add(new((string)row.Properties_.Item("Parent").Value,(string)row.Properties_.Item("Name").Value,(string)row.Properties_.Item("SensorType").Value,(double)row.Properties_.Item("Value").Value));
        });
        return Choose(names,samples);
    }

    internal static Snapshot Choose(Dictionary<string,string> names,List<Reading> samples)
    {
        double? Temp(IEnumerable<Reading> set,string label)=>set.FirstOrDefault(x=>x.Kind=="Temperature" && x.Name==label && x.Value is >0 and <150)?.Value;
        var cpu=samples.Where(x=>x.Parent.Contains("cpu/",StringComparison.OrdinalIgnoreCase));
        var temp=Temp(cpu,"CPU Package")??Temp(cpu,"Core (Tctl/Tdie)")??Temp(cpu,"CPU (Tctl/Tdie)")??
            Temp(cpu,"CPU Die (average)")??Temp(cpu,"Core Max")??Temp(cpu,"Core Average")??
            cpu.Where(x=>x.Kind=="Temperature" && x.Value is >0 and <150 &&
                (x.Name.StartsWith("CPU Core #") || x.Name.StartsWith("Core #")) && !x.Name.Contains("Distance"))
                .Select(x=>(double?)x.Value).Max();
        var gpu=samples.Where(x=>x.Parent.Contains("gpu/",StringComparison.OrdinalIgnoreCase) && names.ContainsKey(x.Parent))
            .GroupBy(x=>x.Parent).Select(g=>new Snapshot(temp,names[g.Key],
                g.FirstOrDefault(x=>x.Kind=="Load" && x.Name=="GPU Core" && x.Value is >=0 and <=100)?.Value,
                Temp(g,"GPU Core"))).OrderByDescending(x=>x.Load).ThenByDescending(x=>x.Temp).FirstOrDefault();
        return gpu??new(temp);
    }
}
