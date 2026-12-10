namespace Conduit.Core.OpenVpn;

/// <summary>An OpenVPN configuration file. <see cref="Id"/> is its full path, case-folded.</summary>
public sealed record Profile(string Id, string Name, string ConfigPath, bool IsUserProfile)
{
    public string Directory => Path.GetDirectoryName(ConfigPath)!;
    public string LogPath => Path.Combine(OpenVpnInstall.UserLogDir, Path.GetFileNameWithoutExtension(ConfigPath) + ".log");
}

/// <summary>Finds profiles in the user's and the machine's config folders, and imports new ones.</summary>
public static class ProfileStore
{
    /// <summary>Directives whose argument is a file next to the config (unless the content is inline).</summary>
    private static readonly HashSet<string> FileDirectives = new(StringComparer.OrdinalIgnoreCase)
    {
        "ca", "cert", "key", "pkcs12", "tls-auth", "tls-crypt", "tls-crypt-v2", "dh", "crl-verify", "auth-user-pass", "secret", "extra-certs",
    };

    public static List<Profile> Scan(OpenVpnInstall install)
    {
        var found = new List<Profile>();
        Add(found, OpenVpnInstall.UserConfigDir, install.ConfigExtension, true);
        Add(found, install.GlobalConfigDir, install.ConfigExtension, false);

        // Same file name in two places: tell them apart by folder.
        foreach (var dup in found.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).SelectMany(g => g).ToList())
        {
            string where = dup.IsUserProfile ? Path.GetFileName(dup.Directory) : "system";
            found[found.IndexOf(dup)] = dup with { Name = $"{dup.Name} ({where})" };
        }
        return [.. found.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static void Add(List<Profile> found, string dir, string ext, bool user)
    {
        if (!System.IO.Directory.Exists(dir)) return;
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
            foreach (string file in System.IO.Directory.EnumerateFiles(dir, "*." + ext, options))
            {
                string full = Path.GetFullPath(file);
                if (found.Any(p => p.Id == Key(full))) continue;
                found.Add(new Profile(Key(full), Path.GetFileNameWithoutExtension(full), full, user));
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Key(string path) => path.ToUpperInvariant();

    /// <summary>
    /// Copies a config into its own folder under the user's config folder, with the key and certificate files it
    /// refers to (only plain names next to the config: never paths that leave its folder). Returns the new path.
    /// </summary>
    public static string Import(string sourcePath, OpenVpnInstall install)
    {
        string name = Path.GetFileNameWithoutExtension(sourcePath);
        string sourceDir = Path.GetDirectoryName(Path.GetFullPath(sourcePath))!;
        string targetDir = Path.Combine(OpenVpnInstall.UserConfigDir, name);
        if (System.IO.Directory.Exists(targetDir))
            throw new IOException($"A profile named “{name}” already exists. Rename the file or delete the existing profile first.");

        System.IO.Directory.CreateDirectory(targetDir);
        string target = Path.Combine(targetDir, name + "." + install.ConfigExtension);
        File.Copy(sourcePath, target);
        foreach (string file in ReferencedFiles(File.ReadLines(sourcePath)))
        {
            string src = Path.Combine(sourceDir, file);
            if (File.Exists(src)) File.Copy(src, Path.Combine(targetDir, file), overwrite: false);
        }
        return target;
    }

    /// <summary>Relative file names in file directives, without inline blocks, absolute paths or "..".</summary>
    internal static IEnumerable<string> ReferencedFiles(IEnumerable<string> lines)
    {
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';' or '<') continue;
            int space = line.IndexOfAny([' ', '\t']);
            if (space < 0 || !FileDirectives.Contains(line[..space].TrimStart('-'))) continue;
            string rest = line[space..].TrimStart();
            string file;
            if (rest[0] is '"' or '\'')
            {
                int close = rest.IndexOf(rest[0], 1);
                if (close < 0) continue;
                file = rest[1..close];
            }
            else
            {
                int end = rest.IndexOfAny([' ', '\t']);
                file = end < 0 ? rest : rest[..end];
            }
            if (file is "[inline]" or "stdin" || Path.IsPathRooted(file) || file.Contains("..") || file.IndexOfAny(['/', '\\', ':']) >= 0) continue;
            yield return file;
        }
    }

    /// <summary>Moves a user profile's folder (or only the file, if it shares the folder) to the Recycle Bin.</summary>
    public static void Delete(Profile profile)
    {
        if (!profile.IsUserProfile) throw new InvalidOperationException("Only your own profiles can be deleted.");
        string dir = profile.Directory;
        bool ownFolder = !string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetFullPath(OpenVpnInstall.UserConfigDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                         && System.IO.Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                             .Count(f => f.EndsWith(Path.GetExtension(profile.ConfigPath), StringComparison.OrdinalIgnoreCase)) == 1;
        if (ownFolder)
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        else
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(profile.ConfigPath, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }
}
