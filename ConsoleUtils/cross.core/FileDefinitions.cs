public enum FileTypes
{
    Directory,
    Executable,
    Libraries,
    Config,
    Script,
    Sourcecode,
    Image,
    Video,
    Document,
    Music,
    Archive,
    Cryptography,
    Immediate,
    Temp,
    OtherKnown,
    Unknown
}

public class FileDefinitions
{

    // int instead of FileTypes: a dictionary of an own type would have to be compiled at every start
    private static readonly Dictionary<string, int> ExtensionLookup = BuildExtensionLookup();

    private static Dictionary<string, int> BuildExtensionLookup()
    {
        var lookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Add(FileTypes type, string[] extensions)
        {
            foreach (string extension in extensions)
                lookup.TryAdd(extension, (int)type); // the first definition wins
        }

        Add(FileTypes.Executable, new string[] {".exe",".com",".pif",".cmd",".bat",".ps1",".msi"});
        Add(FileTypes.Libraries, new string[] {".dll",".sys"});
        Add(FileTypes.Config, new string[] {".ini",".inf", ".cfg", ".conf", ".config", ".json", ".xml", ".yaml", ".yml", ".toml"});
        Add(FileTypes.Script, new string[] {".py",".php",".js",".perl", ".sh"});
        Add(FileTypes.Sourcecode, new string[] {".c",".h",".cpp",".hpp",".cs",".vb",".java",".go",".rs",".kt",".swift",".lua",".rb",".css",".html",".sql",".asm"});
        Add(FileTypes.Image, new string[] { ".arw", ".bmp", ".cbr", ".cbz", ".cr2", ".dvi", ".eps", ".gif", ".heif", ".ico", ".jpeg", ".jpg", ".nef", ".orf", ".pbm", ".pgm", ".png", ".pnm", ".ppm", ".ps", ".raw", ".stl", ".svg", ".tif", ".tiff", ".webp", ".xpm" });
        Add(FileTypes.Video, new string[] {".avi",".flv",".heic",".m2ts",".m2v",".mkv",".mov",".mp4",".mpeg",".mpg",".ogm",".ogv",".ts",".vob",".webm",".wmv"});
        Add(FileTypes.Document, new string[] { ".djvu",".doc",".docx",".dvi",".eml",".eps",".fotd",".key",".odp",".odt",".pdf",".ppt",".pptx",".rtf",".xls",".xlsx" });
        Add(FileTypes.Music, new string[] {".aac",".alac",".ape",".flac",".m4a",".mka",".mp3",".ogg",".opus",".wav",".wma"});
        Add(FileTypes.Archive, new string[] { ".7z", ".a", ".ar", ".bz2", ".deb", ".dmg", ".gz", ".iso", ".lzma", ".par", ".rar", ".rpm", ".tar", ".tc", ".tgz", ".txz", ".xz", ".z", ".Z", ".zip", ".zst" });
        Add(FileTypes.Cryptography, new string[] { ".asc", ".enc", ".gpg", ".p12", ".pfx", ".pgp", ".sig", ".signature", ".cer", ".pem", ".csr", ".crt" });
        Add(FileTypes.Immediate, new string[] { "Makefile","Dockerfile",".o",".obj",".pdb",".pyc",".class"});
        Add(FileTypes.Temp, new string[] { ".bak",".bk",".swn",".swo",".swp",".tmp",".temp" });
        Add(FileTypes.OtherKnown, new string[] { ".txt" });
        return lookup;
    }

    public static FileTypes GetFileTypeByExtension(string Extension)
    {
        if (Extension == null)
            return FileTypes.Unknown;
        return ExtensionLookup.TryGetValue(Extension, out int result) ? (FileTypes)result : FileTypes.Unknown;
    }

}

