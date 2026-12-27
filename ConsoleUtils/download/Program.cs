using Pastel;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;


namespace download
{

    // TODO Output to STDOUT instead File Download: client.DownloadDataAsync

    internal class Program
    {
        static CmdParser cmd;
        static readonly SemaphoreSlim _semaphore = new SemaphoreSlim(0);
        static bool _result = false;
        static bool _debug = false;
        static string filename = "";

        //static long lastUpdate;
        //static long lastBytes = 0;
        static DateTime _startedAt;

        static int Main(string[] args) => ConsoleHelper.Run(() => { MainCore(args); return 0; });

        static void MainCore(string[] args)
        {

            cmd = new CmdParser(args)
            {
                { "help", "", CmdCommandTypes.FLAG, "Show this help." },
                { "headers", "", CmdCommandTypes.FLAG, "Show headers" },
                { "url", "u", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, "Download URL" },
                { "outfile", "O", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, "Output file" },
                { "timeout", "t", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.INT, 0 }
                    }, "Timeout in milliseconds" },
                { "no-proxy", "P", CmdCommandTypes.FLAG, new CmdParameters() {
                        { CmdParameterTypes.BOOL, false }
                    }, "Disable proxy" },
                { "proxy", "p", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, "Overwrite Proxy" },
            };

            cmd.DefaultParameter = "url";
            cmd.Parse();

            string url = cmd["url"].String;
            if (cmd.HasFlag("help") || url == null)
                ShowHelp();

            filename = cmd["outfile"].String;

            if (url != null)
            {
                Uri uri = new Uri(url);
                
                // -O wins. The other names come from the server, so only the bare file name is used.
                if (string.IsNullOrEmpty(filename))
                    filename = SafePath.FileName(GetFilenameFromWebServer(url)) ?? SafePath.FileName(GetFileNameFromUrl(url)) ?? "index.html";

                if (!StartDownloadFile(uri, filename, (int)cmd["timeout"].Int))
                    Environment.Exit(1);
            }
            else
            {
                // this should never happen!
            }
        }
        static void ShowHelp()
        {
            Console.WriteLine($"download, {ConsoleHelper.GetVersionString()}");
            Console.WriteLine($"Usage: {AppDomain.CurrentDomain.FriendlyName} [Options] {{[--url|-u] URL}}");
            Console.WriteLine($"Options:");
            foreach (CmdOption c in cmd.OrderBy(x => x.Name))
            {
                string l = $"  --{c.Name}".Pastel("bright-cyan") + (!string.IsNullOrEmpty(c.ShortName) ? $", {("-" + c.ShortName).Pastel("bright-cyan")}" : "") + (c.Parameters.Count > 0 && c.CmdType != CmdCommandTypes.FLAG ? " <" + string.Join(", ", c.Parameters.Select(x => x.Type.ToString().ToLower().Pastel("cyan")).ToArray()) + ">" : "") + ": " + c.Description;
                Console.WriteLine(l);
            }
            //WriteError("Usage: subnet [ip/cidr|ip/mask|ip number_of_hosts]");
            Exit(0);
        }


        static void Exit(int exitCode)
        {
            windows.core.ConsoleWindow.PauseIfStartedFromExplorer();

            Environment.Exit(exitCode);
        }

        public static bool StartDownloadFile(Uri uri, string path, int timeout)
        {
           
            string _fullPathWhereToSave = Path.GetFullPath(path);
            try
            {
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(_fullPathWhereToSave));

                // an existing file is only replaced after the download was complete
                string partFile = _fullPathWhereToSave + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";

                using (WebClient client = new WebClient())
                {
                    

                    WebProxy proxy = new WebProxy();

                    string cmdProxy = cmd["proxy"].Strings[0];

                    if (cmdProxy != null)
                    {
                        proxy.Address = new Uri(cmdProxy);
                        //proxy.Credentials = new NetworkCredential("usernameHere", "pa****rdHere");  //These can be replaced by user input
                        proxy.UseDefaultCredentials = true;
                        proxy.BypassProxyOnLocal = false;  //still use the proxy for local addresses
                        client.Proxy = proxy;
                    }

                    if (cmd.HasFlag("no-proxy"))
                        client.Proxy = null;

                    

                    Uri usedProxy = client.Proxy?.GetProxy(uri);
                    if (usedProxy != null && usedProxy != uri)
                        Console.WriteLine($"using proxy \"{usedProxy}\"");


                    client.Credentials = CredentialCache.DefaultCredentials;
                    //client.Credentials = new NetworkCredential("username", "password");
                    client.DownloadProgressChanged += WebClientDownloadProgressChanged;
                    client.DownloadFileCompleted += WebClientDownloadCompleted;
                   
                   

                    client.DownloadFileAsync(uri, partFile);
                    bool completed = true;
                    if (timeout == 0)
                        _semaphore.Wait();
                    else if (!_semaphore.Wait(timeout))
                    {
                        completed = false;
                        client.CancelAsync();
                        _semaphore.Wait(5000); // the canceled download has to release the file
                        ConsoleHelper.WriteError($"Timeout after {timeout} ms.");
                    }

                    if (completed && _result)
                        File.Move(partFile, _fullPathWhereToSave, true);
                    else if (File.Exists(partFile))
                        File.Delete(partFile);

                    if (completed && _result && cmd.HasFlag("headers"))
                        ShowHeaders(client.ResponseHeaders);

                    return completed && _result;
                }
            }
            catch (Exception e)
            {
                ConsoleHelper.WriteError("Was not able to download file! " + e.Message);
                return false;
            }
        }

        private static void WebClientDownloadProgressChanged(object sender, DownloadProgressChangedEventArgs e)
        {
            long bytesPerSecond = 0;
            if (_startedAt == default(DateTime))
            {
                _startedAt = DateTime.Now;
            }
            else
            {
                var timeSpan = DateTime.Now - _startedAt;
                if (timeSpan.TotalSeconds > 0)
                {
                    bytesPerSecond = (long)(e.BytesReceived / timeSpan.TotalSeconds);
                }
            }

            string readableBps = UnitHelper.CalculateHumanReadableSize((ulong)bytesPerSecond);
            string readableBytes = UnitHelper.CalculateHumanReadableSize((ulong)e.BytesReceived);
            // -1: the server did not send a length
            string readableBytesTotal = e.TotalBytesToReceive < 0 ? "?" : UnitHelper.CalculateHumanReadableSize((ulong)e.TotalBytesToReceive,1024,1,true);

            Console.Write($"\r{filename} -> {readableBytes}/{readableBytesTotal} ({e.ProgressPercentage}%, {readableBps}/s)".PadRight(ConsoleHelper.Width));
        }

        private static void WebClientDownloadCompleted(object sender, AsyncCompletedEventArgs args)
        {


            if (args.Cancelled)
            {
                Console.WriteLine();
            }
            else if (args.Error != null)
            {
                var response = (args.Error as WebException)?.Response as HttpWebResponse;
                if (response == null)
                {
                    ConsoleHelper.WriteError((args.Error.InnerException ?? args.Error).Message);
                }
                else
                {
                    if (cmd.HasFlag("headers"))
                        ShowHeaders(response.Headers);
                    ConsoleHelper.WriteError($"HTTP Status Code: {(int)response.StatusCode}");
                }
            }
            else
            {
                _result = true;
                Console.WriteLine(Environment.NewLine + "Download finished!");
            }

            _semaphore.Release();
        }

        static void ShowHeaders(WebHeaderCollection headers)
        {
            for (int i = 0; i < headers.Count; ++i)
                foreach (string value in headers.GetValues(i))
                    Console.WriteLine("{0}: {1}", headers.GetKey(i), value);
        }

        static string GetFileNameFromUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
                uri = new Uri(url);

            return Path.GetFileName(uri.LocalPath);
        }

        public static string GetFilenameFromWebServer(string url)
        {
            string result = String.Empty;

            var req = System.Net.WebRequest.Create(url);
            req.Method = "HEAD";
            if (cmd.HasFlag("no-proxy"))
                req.Proxy = null;
            else if (cmd["proxy"].StringIsNotNull)
                req.Proxy = new WebProxy(cmd["proxy"].String) { UseDefaultCredentials = true };
            try
            {
                using (System.Net.WebResponse resp = req.GetResponse())
                {
                    // Try to extract the filename from the Content-Disposition header
                    if (System.Net.Http.Headers.ContentDispositionHeaderValue.TryParse(resp.Headers["Content-Disposition"], out var disposition))
                        result = (disposition.FileNameStar ?? disposition.FileName ?? "").Trim('"');
                }
            }
            catch (Exception ex)
            {
                if (_debug)
                    ConsoleHelper.WriteError(ex);
            }

            return result;
        }
    }
}
