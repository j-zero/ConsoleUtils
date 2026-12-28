using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace known
{
    internal static class OpenSsh
    {
        /// <summary>Git brings its own programs, but those do not find the ssh-agent of Windows. So the ones of Windows are used if they exist.</summary>
        public static string Tool(string name)
        {
            string path = Path.Combine(Environment.SystemDirectory, "OpenSSH", name + ".exe");
            return OperatingSystem.IsWindows() && File.Exists(path) ? path : name;
        }

        /// <summary>Runs a program that uses the console itself. Ctrl+C only ends that program.</summary>
        public static int Run(string name, params string[] arguments)
        {
            ConsoleCancelEventHandler stay = (_, e) => e.Cancel = true;
            Console.CancelKeyPress += stay;
            try
            {
                using var process = Process.Start(new ProcessStartInfo(Tool(name), arguments) { UseShellExecute = false });
                process.WaitForExit();
                return process.ExitCode;
            }
            catch (Win32Exception)
            {
                throw new IOException(name + " is missing, it is part of OpenSSH.");
            }
            finally
            {
                Console.CancelKeyPress -= stay;
            }
        }

        /// <summary>For [user@]host[:port]. Without a port and a user ssh takes those from its config.</summary>
        /// <param name="file">Another file than the known_hosts of ssh.</param>
        public static string[] ConnectArguments(string target, string file = null)
        {
            target = target.Trim();
            int at = target.LastIndexOf('@');
            var (host, port) = HostName.Split(target.Substring(at + 1));
            string user = target.Substring(0, at + 1);
            if (host == "" || host[0] == '-' || user is ['-' or '@', ..] || target.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '*' or '?' or '!' or '|' or ','))
                throw new ArgumentException("This is no server, type it like host, user@host or user@host:2222.");
            var result = new List<string>();
            if (file != null)
                result.AddRange(new[] { "-o", $"UserKnownHostsFile=\"{file}\"" });
            if (port != 22)
                result.AddRange(new[] { "-p", port.ToString() });
            result.Add(user + host);
            return result.ToArray();
        }
    }

    internal enum KeyState { Same, New, Changed, Revoked }

    /// <summary>What a server shows now, compared with the file.</summary>
    internal record ServerKeys(string Host, List<(KeyState State, Line Now, Line Known)> Keys)
    {
        public bool IsChanged => Keys.Any(k => k.State is KeyState.Changed or KeyState.Revoked);
        public bool IsNew => Keys.All(k => k.State == KeyState.New);

        /// <summary>Asks the server with ssh-keyscan. Nobody checks here that it is the right server.</summary>
        public static async Task<ServerKeys> Ask(string name, IReadOnlyList<Line> known)
        {
            var (host, port) = HostName.Split(name);
            if (host.Length == 0 || host[0] == '-' || host.Any(c => char.IsWhiteSpace(c) || c is '*' or '?' or '!' or '|' or ','))
                throw new ArgumentException($"\"{host}\" is no name of a server.");
            var info = new ProcessStartInfo(OpenSsh.Tool("ssh-keyscan")) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
            foreach (string arg in new[] { "-T", "5", "-p", port.ToString(), host })
                info.ArgumentList.Add(arg);
            string output;
            try
            {
                using var process = Process.Start(info);
                process.StandardInput.Close();
                var error = process.StandardError.ReadToEndAsync();
                output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
                await error.ConfigureAwait(false);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (Win32Exception)
            {
                throw new IOException("ssh-keyscan is missing, it is part of OpenSSH.");
            }
            var now = output.Split('\n').Select(l => new Line(l.TrimEnd('\r'), "\n", isNew: true)).Where(l => l.IsEntry).ToList();
            return now.Count == 0 ? throw new IOException($"{name} does not answer.") : Compare(name, now, known);
        }

        public static ServerKeys Compare(string name, IEnumerable<Line> now, IReadOnlyList<Line> known)
        {
            var mine = known.Where(l => l.IsEntry && l.Marker != "@cert-authority" && l.Matches(name)).ToList();
            return new ServerKeys(name, now.Select(line =>
            {
                var same = mine.Where(l => l.Key == line.Key).ToList();
                if (same.FirstOrDefault(l => l.Marker == "@revoked") is { } revoked)
                    return (KeyState.Revoked, line, revoked);
                if (same.Count > 0)
                    return (KeyState.Same, line, same[0]);
                var other = mine.FirstOrDefault(l => l.KeyType == line.KeyType && l.Marker == "");
                return (other == null ? KeyState.New : KeyState.Changed, line, other);
            }).OrderBy(k => k.line.KeyType, StringComparer.Ordinal).ToList());
        }

        /// <summary>The new keys replace the old ones of the same type. Other names of an old entry keep the old key.</summary>
        public void Accept(KnownHosts file)
        {
            if (Keys.Any(k => k.State == KeyState.Revoked))
                throw new InvalidOperationException("One of these keys is revoked, it is not accepted.");
            foreach (var (state, now, known) in Keys)
            {
                if (state == KeyState.Changed)
                {
                    var old = file.Entries.Where(l => l.Marker == "" && l.KeyType == now.KeyType && l.Key != now.Key && l.Matches(Host)).ToList();
                    foreach (var line in old)
                    {
                        string[] others = line.IsHashed ? Array.Empty<string>() : line.Names.Split(',').Where(n => !n.Equals(Host, StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (others.Length == line.Names.Split(',').Length && !line.IsHashed)
                            throw new InvalidOperationException($"The old key belongs to the pattern {line.Names}, change this entry yourself.");
                        if (others.Length > 0) file.Replace(line, line.With(names: string.Join(",", others)));
                        else file.Remove(new[] { line });
                    }
                }
                if (state != KeyState.Same)
                    file.Add(new[] { $"{Host} {now.KeyType} {now.Key}" });
            }
        }
    }
}
