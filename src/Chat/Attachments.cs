using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LocDex;

public partial class Shell
{
    string FileRoot => Path.Combine(Path.GetDirectoryName(storage)!, "Attachments");
    readonly List<string> clipFiles = [];
    bool FilesAllowed()
    {
        if(Current.Temporary){desktop.Notice(this,"Temporary chats are text only.","Temporary chat");return false;}
        if (library.AllowFiles) return true;
        desktop.Notice(this,"Enable file attachments in Settings → Chat & files.","Attachments disabled");
        return false;
    }
    void Attach(object sender,RoutedEventArgs e) => Browse(false);
    void Browse(bool pictures)
    {
        if (!FilesAllowed()) return;
        var picker = new OpenFileDialog { Multiselect=true, Title=pictures ? "Add pictures" : "Attach files",
            Filter=pictures ? "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" : "All files|*.*" };
        var selected=desktop.PickFiles(this,picker);
        if(selected.Length>0) AddFiles(selected);
    }
    void AddFiles(IEnumerable<string> paths)
    {
        if (!FilesAllowed()) return;
        RevealComposer();
        foreach (var path in paths)
        {
            if (!File.Exists(path) || pending.Contains(path,StringComparer.OrdinalIgnoreCase)) continue;
            if (pending.Any(p => Path.GetFileName(p).Equals(Path.GetFileName(path),StringComparison.OrdinalIgnoreCase)))
            {
                desktop.Notice(this,"A file with that name is already attached. Rename one of the files first.",Path.GetFileName(path));
                continue;
            }
            pending.Add(path);
        }
        RefreshFiles();
        Prompt.Focus();
    }
    void DragFiles(object sender,DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = archiveSource==null && !inSettings && library.AllowFiles ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled=true;
    }
    void DropFiles(object sender,DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled=true;
        if (archiveSource==null && !inSettings) AddFiles(files);
    }
    bool PastePicture(bool explicitRequest)
    {
        try
        {
            if (!explicitRequest && desktop.ClipboardFiles() is { Length: > 0 } files)
            {
                AddFiles(files);
                return true;
            }
            if (desktop.ClipboardImage() is { } bitmap)
            {
                if (!FilesAllowed()) return true;
                var clipboard=AppPaths.Child(Path.GetDirectoryName(storage)!,"Clipboard");
                Directory.CreateDirectory(clipboard);
                string temp=AppPaths.Child(clipboard,$"Picture-{Guid.NewGuid():N}.png");
                clipFiles.Add(temp);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = new FileStream(temp,FileMode.CreateNew)) encoder.Save(stream);
                AddFiles([temp]);
                return true;
            }
            if (explicitRequest) desktop.Notice(this,"Copy an image or take a screenshot first.","Paste picture");
        }
        catch (Exception ex) when (ex is IOException or System.Runtime.InteropServices.ExternalException or NotSupportedException or UnauthorizedAccessException)
        { desktop.Notice(this,ex.Message,"Could not paste"); }
        return false;
    }
    protected override void OnClosed(EventArgs e)
    {
        foreach (var temp in clipFiles)
            try { AppPaths.CheckParents(temp);File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        base.OnClosed(e);
    }
    static BitmapImage? Thumbnail(string path,int width)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".tif" or ".tiff")) return null;
        try
        {
            using var stream = File.OpenRead(path);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption=BitmapCacheOption.OnLoad;
            img.DecodePixelWidth=width;
            img.StreamSource=stream;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        { return null; }
    }
    void Picture(string path)
    {
        if (Thumbnail(path,1200) is not { } bitmap) { desktop.Notice(this,"No preview available.","Picture"); return; }
        new Window { Owner=this, Title=Path.GetFileName(path), Width=Math.Min(850,ActualWidth), Height=Math.Min(650,ActualHeight),
            WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=Paint("#181818"),
            Content=new Image { Source=bitmap, Stretch=Stretch.Uniform, Margin=new(12) } }.ShowDialog();
    }
    Button FileChip(string file, Action click)
    {
        var panel = new StackPanel { Orientation=Orientation.Horizontal };
        if (Thumbnail(file,80) is { } img)
            panel.Children.Add(new Image { Width=38, Height=38, Source=img, Stretch=Stretch.UniformToFill, Margin=new(0,0,6,0) });
        panel.Children.Add(new TextBlock { Text=Path.GetFileName(file), MaxWidth=145,
            TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center });
        var button = new Button { Content=panel, Height=44, ToolTip=Path.GetFileName(file), Background=Paint("#333333") };
        button.Click += (_,_) => click();
        return button;
    }
    void RefreshFiles()
    {
        Attachments.Children.Clear();
        foreach (string file in pending)
        {
            var row=new StackPanel { Orientation=Orientation.Horizontal, Margin=new(2) };
            row.Children.Add(FileChip(file, () => {
                if (Thumbnail(file,40) != null) Picture(file);
                else desktop.Notice(this,file,"Attached file");
            }));
            var remove = new Button { Content="×", ToolTip="Remove attachment" };
            remove.Click += (_,_) => { pending.Remove(file); RefreshFiles(); };
            row.Children.Add(remove);
            Attachments.Children.Add(row);
        }
        UpdateSend();
    }
    void UpdateSend()
    {
        var job=Active(Current.Turns);
        bool stop=ShowStop(job,Prompt,pending);
        ShowQueue(new(Current),QueuedMessages);
        Send.IsEnabled = job!=null || (!connecting && !stoppingEngine && (!string.IsNullOrWhiteSpace(Prompt.Text) || pending.Count>0));
        if(SendGlyph!=null)SendGlyph.Text=stop?"\uE71A":"\uE74A";
        Send.ToolTip=stop?"Stop generation":job!=null?"Send follow-up":NeedsControl(Prompt.Text)?"Send (Ctrl+Enter)":"Send (Enter)";
    }
    void RollbackCopies(Turn turn)
    {
        if (turn.AttachmentId==null) return;
        try
        {
            var folder=AppPaths.Child(FileRoot,turn.AttachmentId);
            foreach (var name in turn.Files) File.Delete(AppPaths.Attachment(FileRoot,turn.AttachmentId,name));
            Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    Task<Turn?> SaveTurn()=>SaveTurn(Current,Prompt.Text,pending.ToArray());
    async Task<Turn?> SaveTurn(Chat chat,string text,string[] sources)
    {
        if(sources.Length==0)return new(text.Trim(),[]);
        if(chat.Temporary || !library.AllowFiles){desktop.Notice(this,"Attachments unavailable for this chat.","Attachments");return null;}
        var id=Guid.NewGuid().ToString("N");
        var turn=new Turn(text.Trim(),sources.Select(f=>Path.GetFileName(f)).ToArray(),id);
        try
        {
            await Task.Run(()=>{
                var folder=AppPaths.Child(FileRoot,id);
                Directory.CreateDirectory(folder);
                foreach (string file in sources) File.Copy(file,AppPaths.Attachment(FileRoot,id,Path.GetFileName(file)));
            });
            return turn;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RollbackCopies(turn);
            desktop.Notice(this,ex.Message,"Could not save attachments");
            return null;
        }
    }
    FrameworkElement SavedFile(Turn turn,string name)
    {
        if (!Guid.TryParseExact(turn.AttachmentId,"N",out _) || name!=Path.GetFileName(name) || name.Contains(':'))
            return new TextBlock { Text=name+" · filename only" };
        string path;
        try{path=AppPaths.Attachment(FileRoot,turn.AttachmentId,name);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return new TextBlock {Text="Attachment unavailable"};}
        if (!File.Exists(path)) return new TextBlock { Text=name+" · missing" };
        Button? chip=null;
        chip=FileChip(path,() => {
            var options=new List<(string,Action?)>();
            if (Thumbnail(path,32)!=null) options.Add(("View picture",() => Picture(path)));
            options.Add(("Save a copy…",() => {
                var dialog=new SaveFileDialog { FileName=name, OverwritePrompt=true };
                if (desktop.SaveAs(this,dialog) is not string destination) return;
                try { File.Copy(path,destination,true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { desktop.Notice(this,ex.Message,"Could not save"); }
            }));
            Popup(chip!,options,name);
        });
        return chip;
    }
}
