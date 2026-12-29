using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace LocDex;
public partial class Shell
{
    // Keep the adapter on the original model entry so its public alias stays unchanged.
    internal static byte[] MigrateBasaltVectors(byte[] bytes,string originalConfig,Version version){
        if(version<new Version(0,12,0))return bytes;
        var root=JsonNode.Parse(bytes) as JsonObject??throw new InvalidDataException("Invalid Basalt profile.");
        if(root["models"] is not JsonArray models)throw new InvalidDataException("Missing model catalog.");
        foreach(var entry in models.OfType<JsonObject>()){
            string[] keys=["control-vector-scaled","control-vector","control-vector-layer-range","cvec-mode","cvec-dir"];
            if(!keys.Any(entry.ContainsKey))continue;
            if(entry.ContainsKey("adapter") || entry.ContainsKey("cvec-dir"))
                throw new InvalidDataException("This control vector needs manual migration because it has an adapter or cvec-dir setting.");
            var scaled=entry["control-vector-scaled"];
            if(scaled!=null && entry["control-vector"]!=null)
                throw new InvalidDataException("Multiple legacy vector sources require manual migration.");
            string value=(scaled??entry["control-vector"])?.GetValue<string>()
                ??throw new InvalidDataException("Missing control-vector file.");
            double scale=1;
            if(scaled!=null){
                int split=value.LastIndexOf(':');
                if(split<0 || !double.TryParse(value[(split+1)..],NumberStyles.Float,CultureInfo.InvariantCulture,out scale) ||
                   !double.IsFinite(scale) || scale==0)throw new InvalidDataException("Invalid control-vector scale.");
                value=value[..split];
            }
            if(string.IsNullOrWhiteSpace(value) || value.Contains(','))
                throw new InvalidDataException("Unsupported control-vector file list.");
            if(!Path.IsPathRooted(value))value=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(originalConfig)!,value));
            var mode=entry["cvec-mode"]?.GetValue<string>()??"add";
            if(mode is not ("add" or "project"))throw new InvalidDataException("Unsupported control-vector mode.");
            var adapter=new JsonObject{["file"]=value,["scale"]=scale,["mode"]=mode,["decode-only"]=false};
            if(entry["control-vector-layer-range"] is {} range){
                if(range is not JsonArray layers || layers.Count!=2 ||
                    layers[0] is not JsonValue first || !first.TryGetValue<int>(out var start) ||
                    layers[1] is not JsonValue last || !last.TryGetValue<int>(out var end) || start<0 || end<start)
                    throw new InvalidDataException("Unsupported control-vector layer range.");
                adapter["layers"]=range.DeepClone();
            }
            entry["adapter"]=adapter;
            foreach(var key in keys)entry.Remove(key);
        }
        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(root);
    }
}
