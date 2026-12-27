using System.Collections.Generic;
/// <summary>
/// The colors of all tools. Only names of terminal colors (see Pastel), so that everything fits the color theme of the console.
/// "default" is the text color of the terminal, "bright-black" is the grey for secondary information.
/// </summary>
public class ColorTheme
{
    public static string Directory = "bold blue";
    public static string Share = "yellow";
    public static string File = "default";
    public static string Symlink = "cyan";
    public static string UnknownFileType = "default";
    public static string Error1 = "bright-red";
    public static string Error2 = "red";
    public static string Warning1 = "bright-yellow";
    public static string Warning2 = "yellow";
    public static string Null1 = "bright-black";
    public static string Null2 = "bright-black";
    public static string SpecialChar1 = "bright-green";
    public static string SpecialChar2 = "green";
    public static string Red1 = "bright-red";
    public static string Red2 = "red";
    public static string Comment { get { return "bright-black"; } }
    public static string Default1 { get { return "bright-cyan"; } }
    public static string Default2 { get { return "cyan"; } }
    public static string DarkColor { get { return "blue"; } }
    public static string HighLight2 { get { return "yellow"; } }
    public static string HighLight1 { get { return "bright-yellow"; } }
    public static string OffsetColor {  get { return "bright-black";} }
    public static string OffsetColor2 { get { return "default"; } }
    public static string OffsetColorHighlight { get { return "bright-magenta"; } }
    public static string OffsetColorHighlight2 { get { return "magenta"; } }
    
    public static string Text { get { return "default"; } }
    public static string DarkText { get { return "bright-black"; } }

    private static readonly Dictionary<FileTypes, string> FileTypeColors = new Dictionary<FileTypes, string>()
    {
        {FileTypes.Image, "magenta" },
        {FileTypes.Video, "bold magenta" },
        {FileTypes.Executable, "bold green" },
        {FileTypes.Script, "bold green" },
        {FileTypes.Sourcecode, "bold yellow" },
        {FileTypes.Document, "green" },
        {FileTypes.Music, "cyan" },
        {FileTypes.Archive, "red" },
        {FileTypes.Cryptography,"bright-green" },
        {FileTypes.Immediate, "yellow" },
        {FileTypes.Temp, "bright-black" },
        {FileTypes.OtherKnown, File },
        {FileTypes.Unknown, UnknownFileType }

    };

    public static string GetColorByFileType(FileTypes Type)
    {
        if (FileTypeColors.ContainsKey(Type))
            return FileTypeColors[Type];
        return null;
    }
    public static string GetColorByExtension(string Extension)
    {
        return GetColorByFileType(FileDefinitions.GetFileTypeByExtension(Extension));
    }

    public static string GetColor(byte b, bool isOdd)
    {
        return GetColor((int)b, isOdd);
    }
    public static string GetColor(int b, bool isOdd)
    {
        string color = isOdd ? Default1 : Default2;    // default blue;

        if (b == 0x00)
            color = isOdd ? Null1 : Null2;
        else if (b == 0x0d || b == 0x0a)    // CR LF
            color = isOdd ? SpecialChar1 : SpecialChar2;
        else if (b < 32)
            color = isOdd ? OffsetColorHighlight : OffsetColorHighlight2;
        else if (b > 127 && b <= 254)                   // not ASCII
            color = isOdd ? Warning1 : Warning2;
        else if (b == 0xff)
            color = isOdd ? Red1 : Red2;
        else if (b > 255)
            color = isOdd ? Red1 : Red2;
        else
            color = isOdd ? Default1 : Default2;


        return color;
    }
}

