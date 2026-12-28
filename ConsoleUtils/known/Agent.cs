using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace known
{
    /// <summary>A key of the user: in the agent, as a file in ~/.ssh, or both.</summary>
    internal record AgentKey(byte[] Blob, string Comment, string File, bool Loaded);

    /// <summary>Talks to ssh-agent, see https://datatracker.ietf.org/doc/html/draft-ietf-sshm-ssh-agent.</summary>
    internal static class Agent
    {
        const string WindowsPipe = @"\\.\pipe\openssh-ssh-agent";
        const byte RequestIdentities = 11, IdentitiesAnswer = 12, RemoveIdentity = 18, Success = 6;
        const int MaxAnswer = 1 << 20, TimeoutMs = 3000;

        static string Address => Environment.GetEnvironmentVariable("SSH_AUTH_SOCK") is { Length: > 0 } other ? other : OperatingSystem.IsWindows() ? WindowsPipe : null;

        public static List<(byte[] Blob, string Comment)> List() => ReadIdentities(Send(new[] { RequestIdentities }));

        internal static List<(byte[] Blob, string Comment)> ReadIdentities(byte[] answer)
        {
            if (answer.Length < 5 || answer[0] != IdentitiesAnswer)
                throw new IOException("ssh-agent does not list its keys.");
            int at = 1;
            uint Number()
            {
                if (at + 4 > answer.Length)
                    throw new IOException("ssh-agent sent a wrong answer.");
                at += 4;
                return BinaryPrimitives.ReadUInt32BigEndian(answer.AsSpan(at - 4));
            }
            byte[] Field()
            {
                uint length = Number();
                if (length > answer.Length - at)
                    throw new IOException("ssh-agent sent a wrong answer.");
                at += (int)length;
                return answer.AsSpan(at - (int)length, (int)length).ToArray();
            }
            var result = new List<(byte[], string)>();
            for (uint count = Number(); count > 0; count--)
                result.Add((Field(), Encoding.UTF8.GetString(Field())));
            return result;
        }

        public static void Remove(byte[] blob)
        {
            var message = new byte[5 + blob.Length];
            message[0] = RemoveIdentity;
            BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(1), blob.Length);
            blob.CopyTo(message, 5);
            if (Send(message) is not [Success, ..])
                throw new IOException("ssh-agent did not remove the key.");
        }

        /// <summary>The keys of the agent, then those in ~/.ssh that it does not have.</summary>
        public static List<AgentKey> All(IEnumerable<(byte[] Blob, string Comment)> loaded, string directory)
        {
            var files = new List<(byte[] Blob, string Comment, string File)>();
            if (Directory.Exists(directory))
                foreach (string file in Directory.GetFiles(directory, "*.pub").Order(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        string[] fields = System.IO.File.ReadLines(file).FirstOrDefault("").Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                        string key = file.Substring(0, file.Length - 4);
                        if (fields.Length >= 2 && System.IO.File.Exists(key) && Convert.FromBase64String(fields[1]) is var blob && KeyInfo.TypeOf(blob) == fields[0])
                            files.Add((blob, fields.Length > 2 ? fields[2].Trim() : "", key));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException) { }
                }
            string FileOf(byte[] blob) => files.FirstOrDefault(f => f.Blob.AsSpan().SequenceEqual(blob)).File;
            var result = loaded.Select(k => new AgentKey(k.Blob, k.Comment, FileOf(k.Blob), true)).ToList();
            result.AddRange(files.Where(f => !result.Any(r => r.Blob.AsSpan().SequenceEqual(f.Blob))).Select(f => new AgentKey(f.Blob, f.Comment, f.File, false)));
            return result;
        }

        static byte[] Send(byte[] message)
        {
            string address = Address ?? throw new IOException("No ssh-agent is running, SSH_AUTH_SOCK is not set. Start one with: eval $(ssh-agent)");
            using var timeout = new CancellationTokenSource(TimeoutMs);
            try
            {
                using Stream stream = Connect(address, timeout.Token);
                var request = new byte[4 + message.Length];
                BinaryPrimitives.WriteInt32BigEndian(request, message.Length);
                message.CopyTo(request, 4);
                stream.WriteAsync(request, timeout.Token).AsTask().GetAwaiter().GetResult();
                stream.FlushAsync(timeout.Token).GetAwaiter().GetResult();

                var header = new byte[4];
                stream.ReadExactlyAsync(header, timeout.Token).AsTask().GetAwaiter().GetResult();
                int length = BinaryPrimitives.ReadInt32BigEndian(header);
                if (length is < 1 or > MaxAnswer)
                    throw new IOException("ssh-agent sent a wrong answer.");
                var answer = new byte[length];
                stream.ReadExactlyAsync(answer, timeout.Token).AsTask().GetAwaiter().GetResult();
                return answer;
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or SocketException or FileNotFoundException or DirectoryNotFoundException)
            {
                throw new IOException(OperatingSystem.IsWindows()
                    ? "ssh-agent does not answer. Its service is off by default, start it as administrator: Set-Service ssh-agent -StartupType Automatic; Start-Service ssh-agent"
                    : $"ssh-agent does not answer at {address}.");
            }
        }

        static Stream Connect(string address, CancellationToken token)
        {
            if (OperatingSystem.IsWindows())
            {
                string path = address.Replace('/', '\\');
                const string prefix = @"\\.\pipe\";
                if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    throw new IOException($"SSH_AUTH_SOCK is \"{address}\", but Windows needs a pipe like {WindowsPipe}.");
                var pipe = new NamedPipeClientStream(".", path.Substring(prefix.Length), PipeDirection.InOut, PipeOptions.Asynchronous);
                try { pipe.Connect(1000); }
                catch { pipe.Dispose(); throw; }
                return pipe;
            }
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try { socket.ConnectAsync(new UnixDomainSocketEndPoint(address), token).AsTask().GetAwaiter().GetResult(); }
            catch { socket.Dispose(); throw; }
            return new NetworkStream(socket, true);
        }
    }
}
