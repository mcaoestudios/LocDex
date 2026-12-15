using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace LocDex;
internal sealed partial class ArchiveStore
{
    static void ReadExport(string sourceFile,ArchiveIndex index,Action<ArchiveEntry,List<ArchiveLine>> save,Func<string,bool> allow)
    {
        int imported=0;
        void Parse(Stream stream)
        {
            using var data=JsonDocument.Parse(stream);
            foreach(var chat in data.RootElement.EnumerateArray())
            {
                string id=Str(chat,"id");
                if(id=="")id=Str(chat,"conversation_id");
                if(id=="" || !chat.TryGetProperty("mapping",out var nodes))continue;
                string project=Str(chat,"project_id");
                if(project=="")project="chatgpt";
                if(!allow(project)){imported++;continue;}
                string cursor=Str(chat,"current_node");
                if(cursor=="")cursor=nodes.EnumerateObject().LastOrDefault().Name;
                var lines=new List<ArchiveLine>();
                var seen=new HashSet<string>();
                while(!string.IsNullOrEmpty(cursor) && seen.Add(cursor) && nodes.TryGetProperty(cursor,out var node))
                {
                    cursor=Str(node,"parent");
                    if(!node.TryGetProperty("message",out var m) || m.ValueKind!=JsonValueKind.Object)continue;
                    string role=Str(m.GetProperty("author"),"role");
                    if(role is not ("user" or "assistant") || Str(m,"channel")=="analysis" || Str(m,"recipient") is not ("" or "all"))continue;
                    if(m.TryGetProperty("metadata",out var meta) && meta.ValueKind==JsonValueKind.Object &&
                        meta.TryGetProperty("is_visually_hidden_from_conversation",out var hidden) && hidden.ValueKind==JsonValueKind.True)continue;
                    var content=m.GetProperty("content");
                    if(Str(content,"content_type") is not ("text" or "multimodal_text") || !content.TryGetProperty("parts",out var parts))continue;
                    var text=string.Join("\n",parts.EnumerateArray().Select(p=>p.ValueKind==JsonValueKind.String?p.GetString():"[Attachment]"));
                    if(!string.IsNullOrWhiteSpace(text))lines.Add(new(role=="user"?"You":"ChatGPT",text));
                }
                lines.Reverse();
                string label=Str(chat,"project_name");
                index.Projects[project]=new(label!=""?label:project=="chatgpt"?"Chats":"Project "+project[..Math.Min(8,project.Length)],[],false);
                long updated=chat.TryGetProperty("update_time",out var when) && when.ValueKind==JsonValueKind.Number?(long)when.GetDouble():0;
                bool archived=chat.TryGetProperty("is_archived",out var flag) && flag.ValueKind==JsonValueKind.True;
                save(new(id,Title(Str(chat,"title")),project,updated,archived,false,lines.Count),lines);
                imported++;
            }
        }
        if(Path.GetExtension(sourceFile).Equals(".zip",StringComparison.OrdinalIgnoreCase))
        {
            using var zip=ZipFile.OpenRead(sourceFile);
            foreach(var part in zip.Entries.Where(e=>System.Text.RegularExpressions.Regex.IsMatch(e.Name,@"^conversations(-\d+)?\.json$")))
            {
                using var file=part.Open();
                Parse(file);
            }
        }
        else {using var file=File.OpenRead(sourceFile);Parse(file);}
        if(imported==0)throw new InvalidDataException();
    }
}
