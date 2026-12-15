using System.Runtime.InteropServices;
using System.Text.Json;

namespace LocDex;

internal sealed partial class MonitorReader
{
    // Only use the system driver's NVML when the backend has no GPU sample.
    static class Nvidia
    {
        const string Library="nvml.dll";
        [StructLayout(LayoutKind.Sequential)] internal struct Usage {public uint Gpu,Memory;}
        [StructLayout(LayoutKind.Sequential)] internal struct Memory {public ulong Total,Free,Used;}
        [DllImport(Library),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] internal static extern int nvmlInit_v2();
        [DllImport(Library),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] internal static extern int nvmlShutdown();
        [DllImport(Library),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] internal static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out nint device);
        [DllImport(Library),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] internal static extern int nvmlDeviceGetTemperature(nint device,int sensor,out uint temperature);
        [DllImport(Library),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] internal static extern int nvmlDeviceGetUtilizationRates(nint device,out Usage usage);
        [DllImport(Library),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] internal static extern int nvmlDeviceGetMemoryInfo(nint device,out Memory memory);
        [DllImport(Library),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] internal static extern int nvmlDeviceGetPowerUsage(nint device,out uint milliwatts);
    }

    bool driverOpen,driverMissing;
    JsonElement DriverSample()
    {
        if(driverMissing)return default;
        var devices=pc!.Gpus.Where(n=>n.Contains("NVIDIA",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(devices.Length==0)return default;
        try
        {
            if(!driverOpen && !(driverOpen=Nvidia.nvmlInit_v2()==0)){driverMissing=true;return default;}
            if(Nvidia.nvmlDeviceGetHandleByIndex_v2(0,out var device)!=0)return default;
            var sample=new Dictionary<string,object>();
            if(Nvidia.nvmlDeviceGetTemperature(device,0,out var temp)==0)sample["temp"]=temp;
            if(Nvidia.nvmlDeviceGetUtilizationRates(device,out var load)==0)sample["util"]=load.Gpu;
            if(Nvidia.nvmlDeviceGetMemoryInfo(device,out var memory)==0){
                sample["mem_used"]=memory.Used;sample["mem_total"]=memory.Total;
            }
            if(Nvidia.nvmlDeviceGetPowerUsage(device,out var watts)==0)sample["power"]=watts/1000d;
            if(sample.Count==0)return default;
            sample["name"]=devices.Length==1?devices[0]:"NVIDIA GPU 0";
            return JsonSerializer.SerializeToElement(sample);
        }
        catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            driverMissing=true;return default;
        }
    }
}
