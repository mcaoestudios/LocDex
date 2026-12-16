using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace LocDex;

internal sealed class MonitorSample
{
    internal EspState? Esp;
    internal bool? EngineOnline;
    internal readonly Dictionary<string,string> Values=[];
    internal readonly Dictionary<string,double> Bars=[];
}

// The monitor is a read-only consumer. No inference, startup, job accounting or index commands.
internal sealed partial class MonitorReader : IDisposable
{
    readonly HttpClient http=new(new SocketsHttpHandler {AllowAutoRedirect=false,UseProxy=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(3),MaxResponseContentBufferSize=4*1024*1024};
    static string Backend=>Basalt.Endpoint.TrimEnd('/');
    const double GiB=1073741824;
    static readonly CultureInfo Format=CultureInfo.InvariantCulture;
    static JsonElement Field(JsonElement obj,string name)=>obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(name,out var field)?field:default;
    static string? Text(JsonElement obj,string name)=>Field(obj,name) is {ValueKind:JsonValueKind.String} field?field.GetString():null;
    static double? Number(JsonElement obj,string name)=>Field(obj,name) is {ValueKind:JsonValueKind.Number} f && f.TryGetDouble(out var n) && double.IsFinite(n) && n>=0?n:null;
    static string N(double? value,string pattern="N0",string unit="")=>value.HasValue?value.Value.ToString(pattern,Format)+unit:"—";
    static string Amount(double? used,double? limit)=>N(used)+"/"+N(limit);
    static string Percent(double? value)=>N(value,"0","%");
    static IEnumerable<JsonElement> ArrayItems(JsonElement obj,string name)
    {
        if(Field(obj,name) is {ValueKind:JsonValueKind.Array} items)
            foreach(var item in items.EnumerateArray()) yield return item;
    }
    async Task<JsonDocument?> Get(string address,CancellationToken ct,MonitorSample? healthSample=null)
    {
        try {return JsonDocument.Parse(await http.GetByteArrayAsync(address,ct));}
        catch(HttpRequestException ex) when(healthSample!=null && Basalt.Refused(ex)){healthSample.EngineOnline=false;return null;}
        catch(Exception) when(!ct.IsCancellationRequested){return null;}
    }

    internal async Task<MonitorSample> Read(CancellationToken ct)
    {
        var sample=new MonitorSample();
        var values=sample.Values;
        var healthTask=Get(Backend+"/health",ct,sample);
        var metricsTask=Get(Backend+"/metrics",ct);
        var tempTask=Temperature(ct);
        await Task.WhenAll(healthTask,metricsTask,tempTask);
        using var health=await healthTask;
        using var metrics=await metricsTask;
        var h=health?.RootElement??default;
        var data=metrics?.RootElement??default;
        var engine=Field(data,"engine");
        bool online=Basalt.Online(h);
        if(online)sample.EngineOnline=true;
        string? model=online?Text(h,"model"):null;
        if(!online || Text(engine,"model") is {} mid && mid!=model)data=default;
        var live=Field(data,"live");
        bool loaded=Field(h,"loaded").ValueKind==JsonValueKind.True;
        string? state=Text(live,"state");
        bool busy=state=="reading" || state=="generating";
        values["model"]=model??"Local AI";
        values["state"]=!online?"Offline":Field(h,"loading").ValueKind==JsonValueKind.True?"Loading":
            !loaded?"Unloaded":state switch {"generating"=>"Generating","reading"=>"Reading prompt","idle" or "asleep"=>"Idle",_=>"Online"};
        sample.Esp=Basalt.ParseEsp(h,data);
        values["queued"]=N(Number(live,"queued"));
        var latest=ArrayItems(data,"requests").FirstOrDefault();
        double? prompt=Number(live,"prompt_total")??Number(live,"prompt_tokens");
        var tokens=busy?prompt+(Number(live,"generated")??0):Number(latest,"prompt_tokens")+Number(latest,"output_tokens");
        var limit=Number(h,"max_context")??Number(Field(data,"engine"),"max_context");
        if(loaded && state!=null)
        {
            values["speed1"]=N(busy?Number(live,"tok_s"):0,"0.0");
            values["server1"]=Amount(tokens,limit);
            values["prompt"]=busy?Amount(Number(live,"prompt_read"),prompt)+"  ·  "+N(Number(live,"prefill_tok_s_mean"),"N0"," t/s"):"Idle";
            var hit=Number(latest,"hit_rate")*100;
            values["hit1"]=Percent(busy?Number(live,"hit_rate")*100:hit);
            values["hit2"]=Percent(hit);
            values["speed2"]=N(Number(latest,"decode_tok_s"),"0.0");
            values["previous"]=N(Number(latest,"prompt_tokens"),"N0"," tokens");
            if(limit>0)values["server2"]=Percent((Number(latest,"prompt_tokens")+Number(latest,"output_tokens"))*100/limit);
        }
        Hardware(sample,Field(data,"hardware"),await tempTask);
        if(!values.ContainsKey("stamp"))values["stamp"]="Updated "+DateTime.Now.ToString("T")+"  ·  Missing data shown as —";
        return sample;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus value);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    ulong previousIdle,previousTotal;
    DateTime nextTemperature,nextDetection;
    double? cpuTemperature;
    PcSetup? pc;
    PcSetup.Snapshot sensors=new();
    async Task<double?> Temperature(CancellationToken ct)
    {
        if(DateTime.UtcNow>=nextTemperature)
        {
            nextTemperature=DateTime.UtcNow.AddSeconds(5);
            if(pc==null || (cpuTemperature==null && DateTime.UtcNow>=nextDetection)){
                pc=PcSetup.Detect();
                nextDetection=DateTime.UtcNow.AddMinutes(2);
            }
            sensors=pc.Read();
            cpuTemperature=sensors.Cpu;
            await Task.CompletedTask;
        }
        return cpuTemperature;
    }
    internal static async Task<string> CheckSensors(PcSetup detected)
    {
        try
        {
            using var reader=new MonitorReader{pc=detected,nextDetection=DateTime.UtcNow.AddMinutes(2)};
            if(GetSystemTimes(out reader.previousIdle,out var kernel,out var user))
                reader.previousTotal=kernel+user;
            // Setup has no selected backend yet. Only report hardware detected on this PC.
            var temperature=await reader.Temperature(CancellationToken.None);
            await Task.Delay(200);
            var sample=new MonitorSample();
            reader.Hardware(sample,default,temperature);
            var labels=new Dictionary<string,string>{
                ["cpu"]="CPU usage",["cpuTemp"]="CPU temperature",["ram"]="RAM",
                ["gpu"]="GPU usage",["gpuTemp"]="GPU temperature",["vram"]="VRAM",["power"]="GPU power"};
            var missing=labels.Where(p=>sample.Values.GetValueOrDefault(p.Key,"—")=="—").Select(p=>p.Value).ToArray();
            return missing.Length==0?"All seven hardware readings are available.":
                "Unavailable during setup: "+string.Join(", ",missing)+".";
        }
        catch(Exception){return "Hardware readings could not be verified. Open the monitor to retry.";}
    }

    void Hardware(MonitorSample sample,JsonElement hardware,double? temperature)
    {
        var values=sample.Values;
        values["cpuName"]=pc!.Cpu+"  ·  "+Environment.ProcessorCount+" logical CPUs";
        void Gauge(string key,double? value,double? max,string unit)
        {
            values[key]=N(value,"0",unit);
            if(value.HasValue && max>0)sample.Bars[key]=value.Value/max.Value;
        }
        void Memory(string key,double? used,double? total)
        {
            if(used==null || total is not >0)return;
            sample.Bars[key]=used.Value/total.Value;
            values[key]=N(used/GiB,"0.0")+" / "+N(total/GiB,"0.0"," GiB")+"  "+Percent(used*100/total);
        }
        double? utilization=Number(hardware,"cpu");
        if(GetSystemTimes(out var idle,out var kernel,out var user))
        {
            ulong total=kernel+user;
            if(previousTotal>0 && total>previousTotal && idle>=previousIdle)
                utilization=Math.Clamp(100-100d*(idle-previousIdle)/(total-previousTotal),0,100);
            previousTotal=total;previousIdle=idle;
        }
        Gauge("cpu",utilization,100,"%");
        temperature??=Number(hardware,"cpu_temp_c")??Number(hardware,"cpu_package_temp_c");
        Gauge("cpuTemp",temperature is >0 and <150?temperature:null,100," °C");
        var gpu=ArrayItems(hardware,"gpus").FirstOrDefault();
        if(gpu.ValueKind!=JsonValueKind.Object)gpu=DriverSample();
        bool backend=gpu.ValueKind==JsonValueKind.Object;
        values["gpuName"]=backend?Text(gpu,"name")??(pc.Gpus.Length==1?pc.Gpus[0]:Basalt.Engine+" GPU "+N(Number(gpu,"index"))):
            sensors.Device??(pc.Gpus.Length==0?"GPU unavailable":string.Join(" / ",pc.Gpus));
        Gauge("power",Number(gpu,"power"),Number(gpu,"power_limit")," W");
        Gauge("gpu",backend?Number(gpu,"util"):sensors.Load,100,"%");
        var gpuTemp=backend?Number(gpu,"temp"):sensors.Temp;
        Gauge("gpuTemp",gpuTemp is >0 and <150?gpuTemp:null,100," °C");
        Memory("vram",Number(gpu,"mem_used"),Number(gpu,"mem_total"));
        MemoryStatus ram=new(){Length=(uint)Marshal.SizeOf<MemoryStatus>()};
        if(GlobalMemoryStatusEx(ref ram))Memory("ram",ram.Total-ram.Available,ram.Total);
        else Memory("ram",Number(hardware,"ram_used"),Number(hardware,"ram_total"));
    }
    public void Dispose()
    {
        if(driverOpen){Nvidia.nvmlShutdown();driverOpen=false;}
        http.Dispose();
    }
}

