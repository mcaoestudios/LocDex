using System.IO;
using System.Text.RegularExpressions;

namespace LocDex;

internal static class ProjectCommandScope
{
    // Reject explicit attempts to change the working directory or name external
    // paths. The Windows workspace sandbox remains responsible for isolation.
    internal static string Check(string root,string command){
        if(string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            throw new InvalidDataException("No project command folder is selected.");
        const RegexOptions flags=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        string prefix=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        // Some models explicitly cd to the working directory we already supplied.
        // Permit that exact leading location only, then inspect the remaining command.
        string sameRoot=@"^\s*(?:cd|chdir|sl|set-location)\s+(?:-LiteralPath\s+|-Path\s+)?(?:'"+
            Regex.Escape(prefix)+@"'|\x22"+Regex.Escape(prefix)+@"\x22|"+Regex.Escape(prefix)+@")\s*(?:;|&&)\s*";
        command=Regex.Replace(command,sameRoot,"",flags);
        if(Regex.IsMatch(command,@"(?:^|[;&|\r\n])\s*(?:&\s*)?(?:cd|chdir|sl|set-location|pushd|push-location|popd|pop-location|powershell|pwsh|cmd|invoke-expression|iex)\b",flags) ||
           Regex.IsMatch(command,@"\$HOME\b|\$env:(?:USERPROFILE|HOMEPATH|HOMEDRIVE|TEMP|TMP|APPDATA|LOCALAPPDATA)\b|(?:^|[\\/\s'\x22])\.\.(?:[\\/]|$)",flags))
            throw new InvalidDataException("Keep commands in the selected project folder. Directory changes and external paths are unavailable in workspace commands.");
        foreach(Match match in Regex.Matches(command,@"[a-z]:[\\/]|\\\\",flags)){
            string remainder=command[match.Index..];
            if(!remainder.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) ||
               (remainder.Length>prefix.Length && remainder[prefix.Length] is not ('\\' or '/' or '\'' or '"' or ' ' or '\r' or '\n' or ';' or '|')))
                throw new InvalidDataException("An absolute path points outside the selected project. Use a project-relative path.");
        }
        return command;
    }
}
