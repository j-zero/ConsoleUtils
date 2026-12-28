using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Security.Certificates;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;
using Org.BouncyCastle.X509;
using Pastel;

namespace certy
{
    /// <summary>An error that is shown without a stack trace.</summary>
    internal class CertyError : Exception
    {
        public CertyError(string message) : base(message) { }
    }

    /// <summary>
    /// A TLS client that only collects the certificates of the server. Nothing is validated and nothing is sent after the
    /// certificate, so every server can be inspected, also those with expired, self-signed or unusual certificates, old
    /// protocol versions or algorithms that the operating system does not know.
    /// </summary>
    internal class CertificateCollector : DefaultTlsClient
    {
        private readonly string _serverName;

        public List<byte[]> Chain { get; } = new List<byte[]>();
        public ProtocolVersion NegotiatedVersion { get; private set; }

        public CertificateCollector(string serverName) : base(new BcTlsCrypto(new SecureRandom()))
        {
            _serverName = serverName;
        }

        protected override ProtocolVersion[] GetSupportedVersions() => ProtocolVersion.TLSv13.DownTo(ProtocolVersion.TLSv10);

        protected override IList<ServerName> GetSniServerNames()
        {
            if (string.IsNullOrEmpty(_serverName) || IPAddress.TryParse(_serverName, out _))
                return null; // no SNI for IP addresses
            return new List<ServerName> { new ServerName(NameType.host_name, Encoding.ASCII.GetBytes(_serverName)) };
        }

        public override void NotifyServerVersion(ProtocolVersion serverVersion)
        {
            base.NotifyServerVersion(serverVersion);
            NegotiatedVersion = serverVersion;
        }

        public override TlsAuthentication GetAuthentication() => new Collector(this);

        private class Collector : TlsAuthentication
        {
            private readonly CertificateCollector _owner;
            public Collector(CertificateCollector owner) { _owner = owner; }

            public void NotifyServerCertificate(TlsServerCertificate serverCertificate)
            {
                foreach (var certificate in serverCertificate.Certificate.GetCertificateList())
                    _owner.Chain.Add(certificate.GetEncoded());
                // that is all we need, the rest of the handshake is not needed
                throw new OperationCanceledException("certificates received");
            }

            public TlsCredentials GetClientCredentials(CertificateRequest certificateRequest) => null;
        }
    }

    internal class Program
    {
        static string Good => "bright-green";
        static string Warn => "yellow";
        static string Warn2 => "bright-yellow";
        static string Bad => "bright-red";
        static string Bad2 => "red";
        static string HeaderColor => ColorTheme.OffsetColorHighlight;
        static string HeaderColor2 => ColorTheme.OffsetColorHighlight2;

        static readonly string[] SanTypeNames = { "otherName", "rfc822Name", "dNSName", "x400Address", "directoryName", "ediPartyName", "uniformResourceIdentifier", "IPAddress", "registeredID" };

        static CmdParser cmd;
        static string host;

        static int Main(string[] args) => ConsoleHelper.Run(() => MainCore(args));

        static int MainCore(string[] args)
        {
            cmd = new CmdParser(args)
            {
                { "help", "", CmdCommandTypes.FLAG, "Show this help." },
                { "host", "h", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.STRING, null }
                    }, "Host name or IP address" },
                { "port", "p", CmdCommandTypes.PARAMETER, new CmdParameters() {
                        { CmdParameterTypes.INT, 443 }
                    }, "Port (default 443, 587 for smtp)" },
                { "protocol", "P", CmdCommandTypes.PARAMETER, new CmdParameters() {
                    { CmdParameterTypes.STRING, "tcp" }
                }, "tcp (same as ssl): TLS right away, http: through the system proxy, smtp: STARTTLS (port 465: TLS right away)" },
                { "sni", "", CmdCommandTypes.PARAMETER, new CmdParameters() {
                    { CmdParameterTypes.STRING, null }
                }, "Server name to ask for (default: the host)" },
                { "timeout", "t", CmdCommandTypes.PARAMETER, new CmdParameters() {
                    { CmdParameterTypes.INT, 5000 }
                }, "Timeout in milliseconds (default 5000)" },
                { "no-proxy", "", CmdCommandTypes.FLAG, new CmdParameters() {
                        { CmdParameterTypes.BOOL, false }
                    }, "Do not use the system proxy (protocol http)" },
                { "extended", "e", CmdCommandTypes.FLAG, new CmdParameters() {
                        { CmdParameterTypes.BOOL, false }
                    }, "Shows extended informations" },
                { "chain", "c", CmdCommandTypes.FLAG, new CmdParameters() {
                        { CmdParameterTypes.BOOL, false }
                    }, "Shows the certificate chain as the server sends it" },
                { "pem", "", CmdCommandTypes.FLAG, new CmdParameters() {
                        { CmdParameterTypes.BOOL, false }
                    }, "Show PEM format only" },
            };

            cmd.DefaultParameter = "host";
            cmd.Parse();

            host = cmd["host"].String;
            string protocol = cmd["protocol"].String.ToLowerInvariant();
            int timeout = (int)cmd["timeout"].Int;

            if (cmd.HasFlag("help") || host == null)
            {
                ShowHelp();
                return cmd.HasFlag("help") ? 0 : 1;
            }

            // host:port and https://host[:port]/... are accepted
            ParseHostAndPort(ref host, out int? portInUrl);
            int port = cmd["port"].WasUserSet ? (int)cmd["port"].Int : portInUrl ?? (protocol == "smtp" ? 587 : 443);
            string sni = cmd["sni"].String ?? host;

            List<Org.BouncyCastle.X509.X509Certificate> chain = protocol switch
            {
                "tcp" or "ssl" => FetchChain(Connect(host, port, timeout), sni),
                "http" => FetchChain(ConnectThroughProxy(host, port, timeout, cmd["no-proxy"].Bool), sni),
                // 465 speaks TLS from the beginning, all others have to be asked for it
                "smtp" => FetchChain(port == 465 ? Connect(host, port, timeout) : ConnectSmtp(host, port, timeout), sni),
                _ => throw new CertyError($"Unknown protocol \"{protocol}\". Use tcp, ssl, http or smtp."),
            };

            Show(chain);
            return 0;
        }

        static void ParseHostAndPort(ref string value, out int? port)
        {
            port = null;
            if (value.Contains("://") && Uri.TryCreate(value, UriKind.Absolute, out var uri))
            {
                value = uri.Host;
                if (!uri.IsDefaultPort || value.Length > 0)
                    port = uri.Port;
                return;
            }
            int colon = value.LastIndexOf(':');
            if (colon > 0 && value.IndexOf(':') == colon && int.TryParse(value[(colon + 1)..], out int p)) // host:port, not an IPv6 address
            {
                value = value[..colon];
                port = p;
            }
        }

        // ---- connecting ----------------------------------------------------------------------

        static Stream Connect(string hostName, int port, int timeout)
        {
            var client = new TcpClient();
            try
            {
                if (!client.ConnectAsync(hostName, port).Wait(timeout))
                {
                    client.Dispose();
                    throw new CertyError($"Timeout connecting to {hostName}:{port}.");
                }
            }
            catch (AggregateException ex) when (ex.InnerException is SocketException se)
            {
                client.Dispose();
                throw new CertyError($"Cannot connect to {hostName}:{port}: {se.Message}");
            }
            client.ReceiveTimeout = timeout;
            client.SendTimeout = timeout;
            return client.GetStream();
        }

        /// <summary>HTTPS through the system proxy: connects to the proxy and asks it for a tunnel with CONNECT.</summary>
        static Stream ConnectThroughProxy(string hostName, int port, int timeout, bool noProxy)
        {
            Uri target = new Uri($"https://{hostName}:{port}");
            Uri proxyUri = null;
            if (!noProxy)
            {
                var proxy = WebRequest.GetSystemWebProxy();
                if (!proxy.IsBypassed(target))
                    proxyUri = proxy.GetProxy(target);
            }
            if (proxyUri == null || proxyUri == target)
                return Connect(hostName, port, timeout);

            Console.Error.WriteLine($"Using proxy: {proxyUri}".Pastel(ColorTheme.Comment));
            var stream = Connect(proxyUri.Host, proxyUri.Port, timeout);
            var request = Encoding.ASCII.GetBytes($"CONNECT {hostName}:{port} HTTP/1.1\r\nHost: {hostName}:{port}\r\nProxy-Connection: keep-alive\r\n\r\n");
            stream.Write(request, 0, request.Length);

            string status = ReadLine(stream);
            if (!status.Contains(" 200"))
                throw new CertyError($"The proxy refused the connection: {status}");
            while (ReadLine(stream).Length > 0) { } // headers of the answer
            return stream;
        }

        /// <summary>SMTP with STARTTLS: the connection starts unencrypted and is switched to TLS.</summary>
        static Stream ConnectSmtp(string hostName, int port, int timeout)
        {
            var stream = Connect(hostName, port, timeout);

            Expect(stream, "220", "greeting");
            SendLine(stream, "EHLO certy.local");
            string capabilities = ReadSmtpReply(stream, "250", "EHLO");
            if (!capabilities.Contains("STARTTLS", StringComparison.OrdinalIgnoreCase))
                throw new CertyError("The server does not offer STARTTLS.");
            SendLine(stream, "STARTTLS");
            Expect(stream, "220", "STARTTLS");
            return stream;
        }

        static void SendLine(Stream stream, string line)
        {
            var data = Encoding.ASCII.GetBytes(line + "\r\n");
            stream.Write(data, 0, data.Length);
        }

        // reads byte by byte: after STARTTLS nothing of the TLS handshake may be swallowed by a buffer
        static string ReadLine(Stream stream)
        {
            var sb = new StringBuilder();
            int b;
            while ((b = stream.ReadByte()) >= 0)
            {
                if (b == '\n')
                    break;
                if (b != '\r')
                    sb.Append((char)b);
                if (sb.Length > 8192)
                    throw new CertyError("The server answer is too long.");
            }
            if (b < 0 && sb.Length == 0)
                throw new CertyError("The server closed the connection.");
            return sb.ToString();
        }

        static string ReadSmtpReply(Stream stream, string code, string what)
        {
            var all = new StringBuilder();
            while (true)
            {
                string line = ReadLine(stream);
                all.AppendLine(line);
                if (!line.StartsWith(code))
                    throw new CertyError($"Unexpected answer to {what}: {line}");
                if (line.Length < 4 || line[3] != '-')
                    return all.ToString();
            }
        }

        static void Expect(Stream stream, string code, string what) => ReadSmtpReply(stream, code, what);

        static List<Org.BouncyCastle.X509.X509Certificate> FetchChain(Stream stream, string serverName)
        {
            var collector = new CertificateCollector(serverName);
            try
            {
                var protocol = new TlsClientProtocol(stream);
                try
                {
                    protocol.Connect(collector);
                }
                catch (Exception) when (collector.Chain.Count > 0)
                {
                    // the certificates are there, aborting the handshake after them is intended
                }
            }
            catch (Exception ex) when (ex is TlsException or IOException)
            {
                throw new CertyError($"TLS handshake failed: {ex.Message}");
            }
            finally
            {
                stream.Dispose();
            }

            if (collector.Chain.Count == 0)
                throw new CertyError("The server did not send a certificate.");

            var parser = new X509CertificateParser();
            return collector.Chain.Select(der => parser.ReadCertificate(der)).ToList();
        }

        // ---- output --------------------------------------------------------------------------

        static void Show(List<Org.BouncyCastle.X509.X509Certificate> chain)
        {
            bool pem = cmd.HasFlag("pem");
            bool showChain = cmd.HasFlag("chain");
            bool extended = cmd.HasFlag("extended");

            if (showChain && !pem)
                Console.WriteLine("Certificate:\n".Pastel(HeaderColor));

            PrintCertificate(chain[0], extended, checkHost: true);

            if (showChain && chain.Count > 1)
            {
                if (!pem)
                    Console.WriteLine("\nChain:".Pastel(HeaderColor));
                for (int i = 1; i < chain.Count; i++)
                {
                    if (!pem)
                        Console.WriteLine($"\n#{i + 1}".Pastel(HeaderColor));
                    PrintCertificate(chain[i], extended, checkHost: false);
                }
            }

            if (showChain && !pem)
            {
                Console.WriteLine();
                for (int i = 0; i < chain.Count; i++)
                    Console.WriteLine($"{("#" + (i + 1)).PadRight(4)} {ChainLink(chain, i)}");
            }
        }

        // is the certificate signed by the next one of the chain? (what the server sends is not always complete)
        static string ChainLink(List<Org.BouncyCastle.X509.X509Certificate> chain, int i)
        {
            var cert = chain[i];
            string name = CommonName(cert.SubjectDN);
            if (cert.IssuerDN.Equivalent(cert.SubjectDN))
            {
                bool selfSigned = Verify(cert, cert);
                return $"{name} is self-signed{(selfSigned ? "" : " (the signature does not match)".Pastel(Bad))}".Replace("is self-signed", "is self-signed".Pastel(Warn));
            }
            if (i + 1 >= chain.Count)
                return $"{name} {"is issued by".Pastel(ColorTheme.Comment)} {CommonName(cert.IssuerDN)} {"(not sent by the server)".Pastel(Warn2)}";
            return Verify(cert, chain[i + 1])
                ? $"{name} {"is signed by".Pastel(Good)} #{i + 2}"
                : $"{name} {"is NOT signed by".Pastel(Bad)} #{i + 2}";
        }

        static bool Verify(Org.BouncyCastle.X509.X509Certificate cert, Org.BouncyCastle.X509.X509Certificate issuer)
        {
            try
            {
                cert.Verify(issuer.GetPublicKey());
                return true;
            }
            catch (Exception ex) when (ex is InvalidKeyException or CertificateException or SignatureException or ArgumentException or NotSupportedException)
            {
                return false;
            }
        }

        static string CommonName(Org.BouncyCastle.Asn1.X509.X509Name name)
        {
            var values = name.GetValueList(Org.BouncyCastle.Asn1.X509.X509Name.CN);
            return values.Count > 0 ? string.Join(", ", values.Cast<object>()) : name.ToString();
        }

        static string Pem(Org.BouncyCastle.X509.X509Certificate cert)
        {
            string base64 = Convert.ToBase64String(cert.GetEncoded());
            var sb = new StringBuilder("-----BEGIN CERTIFICATE-----\n");
            for (int i = 0; i < base64.Length; i += 64)
                sb.Append(base64, i, Math.Min(64, base64.Length - i)).Append('\n');
            return sb.Append("-----END CERTIFICATE-----").ToString();
        }

        static void PrintCertificate(Org.BouncyCastle.X509.X509Certificate cert, bool extended, bool checkHost)
        {
            if (cmd.HasFlag("pem"))
            {
                Console.WriteLine(Pem(cert));
                return;
            }

            int maxDescLength = ConsoleHelper.Width - 2;
            int padding = 21;

            // subject names
            ConsoleHelper.WriteSplittedKeyValue("Common names: ".Pastel(HeaderColor2), CommonName(cert.SubjectDN), maxDescLength, padding);
            Console.WriteLine();

            var sans = GetAlternativeNames(cert);
            if (sans.Count > 0)
            {
                var colored = new List<string>();
                foreach (var (type, value) in sans)
                {
                    string label = extended ? $" ({SanTypeNames[type]})" : "";
                    if (type == 2) // dNSName
                        colored.Add($"{value.Pastel(InetHelper.IsFqdn(value.TrimStart('*', '.')) ? Good : Warn2)}{label}");
                    else
                        colored.Add($"{value.Pastel(Bad)}{label}");
                }
                ConsoleHelper.WriteSplittedKeyValue("Alternate names: ".Pastel(HeaderColor2), colored.ToArray(), ", ", maxDescLength, padding);
                Console.WriteLine();
            }

            if (checkHost && !string.IsNullOrEmpty(host))
            {
                Console.Write("Host name:".PadRight(padding).Pastel(HeaderColor2));
                Console.WriteLine(MatchesHost(cert, sans, host)
                    ? $"{"matches".Pastel(Good)} {host}"
                    : $"{"does NOT match".Pastel(Bad)} {host}");
            }

            Console.Write("Issuer: ".PadRight(padding).Pastel(HeaderColor2));
            ConsoleHelper.WriteSplittedText(CommonName(cert.IssuerDN), maxDescLength, "", 0, ColorTheme.Text);
            Console.WriteLine();

            // public key
            var (keyAlgo, bits, detail) = DescribePublicKey(cert);
            Console.Write("Public key:".PadRight(padding).Pastel(HeaderColor2));
            Console.WriteLine($"{ColorKeyAlgorithm(keyAlgo)}{(detail != null ? " " + detail : "")}, {ColorKeySize(keyAlgo, bits)} bits");

            Console.Write("Serial number:".PadRight(padding).Pastel(HeaderColor2));
            Console.WriteLine(cert.SerialNumber.ToString(16).ToLowerInvariant());

            byte[] der = cert.GetEncoded();
            Console.Write("Thumbprint:".PadRight(padding).Pastel(HeaderColor2));
            Console.WriteLine(Convert.ToHexString(SHA1.HashData(der)).ToLowerInvariant());
            if (extended)
            {
                Console.Write("Thumbprint (SHA-256):".PadRight(padding).Pastel(HeaderColor2));
                Console.WriteLine(Convert.ToHexString(SHA256.HashData(der)).ToLowerInvariant());
            }

            Console.Write("Signature algorithm:".PadRight(padding).Pastel(HeaderColor2));
            Console.WriteLine(ColorSignature(cert.SigAlgName, extended ? cert.SigAlgOid : null));

            DateTime notBefore = cert.NotBefore.ToLocalTime();
            DateTime notAfter = cert.NotAfter.ToLocalTime();

            Console.Write("Not before:".PadRight(padding).Pastel(HeaderColor2));
            if (notBefore > DateTime.Now)
                Console.WriteLine($"{notBefore.ToShortDateString().Pastel(Bad)} {notBefore.ToShortTimeString().Pastel(Bad2)}  {"(not valid yet)".Pastel(Bad)}");
            else
                Console.WriteLine($"{notBefore.ToShortDateString().Pastel(ColorTheme.Default1)} {notBefore.ToShortTimeString().Pastel(ColorTheme.Default2)}");

            Console.Write("Not after:".PadRight(padding).Pastel(HeaderColor2));
            if (notAfter < DateTime.Now)
                Console.WriteLine($"{notAfter.ToShortDateString().Pastel(Bad)} {notAfter.ToShortTimeString().Pastel(Bad2)}  {"(expired)".Pastel(Bad)}");
            else if (notAfter < DateTime.Now.AddDays(30))
                Console.WriteLine($"{notAfter.ToShortDateString().Pastel(Warn)} {notAfter.ToShortTimeString().Pastel(Warn2)}  {$"({(int)(notAfter - DateTime.Now).TotalDays} days left)".Pastel(Warn)}");
            else
                Console.WriteLine($"{notAfter.ToShortDateString().Pastel(ColorTheme.Default1)} {notAfter.ToShortTimeString().Pastel(ColorTheme.Default2)}");

            if (!extended)
                return;

            Console.Write("Subject:".PadRight(padding).Pastel(HeaderColor2));
            ConsoleHelper.WriteSplittedText(cert.SubjectDN.ToString(), maxDescLength, "", 0, ColorTheme.Text);
            Console.WriteLine();

            Console.Write("Issuer (DN):".PadRight(padding).Pastel(HeaderColor2));
            ConsoleHelper.WriteSplittedText(cert.IssuerDN.ToString(), maxDescLength, "", 0, ColorTheme.Text);
            Console.WriteLine();

            Console.Write("Version:".PadRight(padding).Pastel(HeaderColor2));
            Console.WriteLine($"{cert.Version}");

            string usage = DescribeKeyUsage(cert);
            if (usage != null)
            {
                Console.Write("Key usage:".PadRight(padding).Pastel(HeaderColor2));
                Console.WriteLine(usage);
            }
            var eku = SafeExtendedKeyUsage(cert);
            if (eku.Count > 0)
            {
                Console.Write("Extended key usage:".PadRight(padding).Pastel(HeaderColor2));
                Console.WriteLine(string.Join(", ", eku));
            }
            int ca = cert.GetBasicConstraints();
            Console.Write("CA:".PadRight(padding).Pastel(HeaderColor2));
            Console.WriteLine(ca >= 0 ? $"{"yes".Pastel(Warn)}{(ca == int.MaxValue ? "" : $", path length {ca}")}" : "no");

            Console.WriteLine("\nPublic key (binary):".Pastel(HeaderColor2));
            SimpleHexDump(cert.CertificateStructure.SubjectPublicKeyInfo.PublicKey.GetBytes());

            foreach (string oid in cert.GetCriticalExtensionOids().Concat(cert.GetNonCriticalExtensionOids()).OrderBy(o => o, StringComparer.Ordinal))
            {
                if (oid == "2.5.29.17") // alternate names are shown above
                    continue;
                bool critical = cert.GetCriticalExtensionOids().Contains(oid);
                Console.WriteLine($"\n{ExtensionName(oid)} ({oid}){(critical ? " critical" : "")}:".Pastel(HeaderColor2));
                var value = cert.GetExtensionValue(new DerObjectIdentifier(oid));
                SimpleHexDump(value?.GetOctets());
            }

            Console.WriteLine("\nPEM:".Pastel(HeaderColor2));
            Console.WriteLine(Pem(cert));
        }

        // ---- certificate details -------------------------------------------------------------

        static List<(int Type, string Value)> GetAlternativeNames(Org.BouncyCastle.X509.X509Certificate cert)
        {
            var result = new List<(int, string)>();
            try
            {
                var names = cert.GetSubjectAlternativeNames();
                if (names == null)
                    return result;
                foreach (var entry in names)
                {
                    int type = Convert.ToInt32(entry[0]);
                    string value = entry[1] switch
                    {
                        string s => s,
                        Asn1Encodable asn1 => asn1.ToString(),
                        _ => entry[1]?.ToString() ?? "",
                    };
                    result.Add((Math.Clamp(type, 0, SanTypeNames.Length - 1), value));
                }
            }
            catch (Exception ex) when (ex is CertificateParsingException or InvalidCastException or ArgumentException)
            {
                // an unreadable extension must not stop the output
            }
            return result;
        }

        static bool MatchesHost(Org.BouncyCastle.X509.X509Certificate cert, List<(int Type, string Value)> sans, string hostName)
        {
            bool isIp = IPAddress.TryParse(hostName, out var ip);
            if (isIp)
                return sans.Any(s => s.Type == 7 && IPAddress.TryParse(s.Value, out var other) && other.Equals(ip));

            var dnsNames = sans.Where(s => s.Type == 2).Select(s => s.Value).ToList();
            if (dnsNames.Count == 0) // without alternate names the common name counts
                dnsNames = CommonName(cert.SubjectDN).Split(", ").ToList();

            return dnsNames.Any(pattern => NameMatches(pattern, hostName));
        }

        static bool NameMatches(string pattern, string hostName)
        {
            pattern = pattern.ToLowerInvariant();
            hostName = hostName.ToLowerInvariant().TrimEnd('.');
            if (!pattern.StartsWith("*."))
                return pattern == hostName;
            // a wildcard stands for exactly one label
            int dot = hostName.IndexOf('.');
            return dot > 0 && hostName[(dot + 1)..] == pattern[2..];
        }

        static (string Algorithm, int Bits, string Detail) DescribePublicKey(Org.BouncyCastle.X509.X509Certificate cert)
        {
            var info = cert.CertificateStructure.SubjectPublicKeyInfo;
            try
            {
                switch (PublicKeyFactory.CreateKey(info))
                {
                    case RsaKeyParameters rsa:
                        return ("RSA", rsa.Modulus.BitLength, null);
                    case ECPublicKeyParameters ec:
                        string curve = null;
                        if (info.Algorithm.Parameters is DerObjectIdentifier curveOid)
                            curve = ECNamedCurveTable.GetName(curveOid);
                        return ("ECDSA", ec.Parameters.Curve.FieldSize, curve != null ? $"({curve})" : null);
                    case DsaPublicKeyParameters dsa:
                        return ("DSA", dsa.Parameters.P.BitLength, null);
                    case Ed25519PublicKeyParameters:
                        return ("Ed25519", 256, null);
                    case Ed448PublicKeyParameters:
                        return ("Ed448", 456, null);
                    case DHPublicKeyParameters dh:
                        return ("DH", dh.Parameters.P.BitLength, null);
                    case ElGamalPublicKeyParameters eg:
                        return ("ElGamal", eg.Parameters.P.BitLength, null);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or InvalidOperationException)
            {
                // an algorithm BouncyCastle does not know: the object identifier is shown instead
            }
            return (info.Algorithm.Algorithm.Id, info.PublicKey.GetBytes().Length * 8, null);
        }

        static string ColorKeyAlgorithm(string algo) => algo switch
        {
            "RSA" => algo.Pastel(Warn),
            "ECDSA" or "Ed25519" or "Ed448" => algo.Pastel(Good),
            _ => algo.Pastel(Bad),
        };

        static string ColorKeySize(string algo, int bits)
        {
            if (algo == "RSA" || algo == "DSA" || algo == "DH" || algo == "ElGamal")
                return bits < 2048 ? bits.ToString().Pastel(Bad) : bits < 3072 ? bits.ToString().Pastel(Warn2) : bits.ToString().Pastel(Good);
            if (algo == "ECDSA")
                return bits < 224 ? bits.ToString().Pastel(Bad) : bits.ToString().Pastel(Good);
            return algo.StartsWith("Ed") ? bits.ToString().Pastel(Good) : bits.ToString().Pastel(Bad2);
        }

        static string ColorSignature(string name, string oid)
        {
            string upper = name.ToUpperInvariant();
            string color = upper.StartsWith("MD2") || upper.StartsWith("MD5") || upper.StartsWith("SHA1WITH") || upper.StartsWith("SHA-1")
                ? Bad
                : Good;
            return name.Pastel(color) + (oid != null ? $" ({oid})" : "");
        }

        static string DescribeKeyUsage(Org.BouncyCastle.X509.X509Certificate cert)
        {
            var usage = cert.GetKeyUsage();
            if (usage == null)
                return null;
            string[] names = { "digitalSignature", "nonRepudiation", "keyEncipherment", "dataEncipherment", "keyAgreement", "keyCertSign", "cRLSign", "encipherOnly", "decipherOnly" };
            var set = names.Where((n, i) => i < usage.Length && usage[i]).ToList();
            return set.Count == 0 ? null : string.Join(", ", set);
        }

        static List<string> SafeExtendedKeyUsage(Org.BouncyCastle.X509.X509Certificate cert)
        {
            try
            {
                return (cert.GetExtendedKeyUsage() ?? new List<DerObjectIdentifier>()).Select(o => o.Id switch
                {
                    "1.3.6.1.5.5.7.3.1" => "serverAuth",
                    "1.3.6.1.5.5.7.3.2" => "clientAuth",
                    "1.3.6.1.5.5.7.3.3" => "codeSigning",
                    "1.3.6.1.5.5.7.3.4" => "emailProtection",
                    "1.3.6.1.5.5.7.3.8" => "timeStamping",
                    "1.3.6.1.5.5.7.3.9" => "OCSPSigning",
                    _ => o.Id,
                }).ToList();
            }
            catch (Exception ex) when (ex is CertificateParsingException or ArgumentException)
            {
                return new List<string>();
            }
        }

        static string ExtensionName(string oid) => oid switch
        {
            "2.5.29.9" => "Subject Directory Attributes",
            "2.5.29.14" => "Subject Key Identifier",
            "2.5.29.15" => "Key Usage",
            "2.5.29.17" => "Subject Alternative Name",
            "2.5.29.18" => "Issuer Alternative Name",
            "2.5.29.19" => "Basic Constraints",
            "2.5.29.30" => "Name Constraints",
            "2.5.29.31" => "CRL Distribution Points",
            "2.5.29.32" => "Certificate Policies",
            "2.5.29.35" => "Authority Key Identifier",
            "2.5.29.37" => "Extended Key Usage",
            "1.3.6.1.5.5.7.1.1" => "Authority Information Access",
            "1.3.6.1.5.5.7.1.12" => "Logotype",
            "1.3.6.1.4.1.11129.2.4.2" => "Signed Certificate Timestamps",
            "1.3.6.1.4.1.311.20.2" => "Certificate Template Name",
            "1.3.6.1.4.1.311.21.7" => "Certificate Template",
            _ => "Extension",
        };

        // ---- help and hex dump ---------------------------------------------------------------

        static void ShowHelp()
        {
            Console.WriteLine($"certy, {ConsoleHelper.GetVersionString(ColorTheme.Default1, ColorTheme.Default2)}");
            Console.WriteLine($"Usage: {AppDomain.CurrentDomain.FriendlyName} [Options] {{[--host|-h] host[:port] [--port|-p]}}");
            Console.WriteLine("Shows the certificate of a server. Certificates are read with BouncyCastle, nothing is validated.");
            Console.WriteLine("Options:");
            foreach (CmdOption c in cmd.OrderBy(x => x.Name))
            {
                string l = $"  --{c.Name}".Pastel(ColorTheme.Default1)
                    + (!string.IsNullOrEmpty(c.ShortName) ? $", {("-" + c.ShortName).Pastel(ColorTheme.Default1)}" : "")
                    + (c.Parameters.Count > 0 && c.CmdType != CmdCommandTypes.FLAG
                        ? " <" + string.Join(", ", c.Parameters.Select(x => x.Type.ToString().ToLower().Pastel(ColorTheme.Default2)).ToArray()) + ">"
                        : "")
                    + ": " + c.Description;
                Console.WriteLine(l);
            }
            Console.WriteLine();
            Console.WriteLine("Examples:");
            Console.WriteLine("  certy example.org                  certificate of example.org:443");
            Console.WriteLine("  certy mail.example.org -P smtp     STARTTLS on port 587");
            Console.WriteLine("  certy 192.168.1.1 -p 8443 -c -e    chain and details of a device with its own certificate");
            Console.WriteLine("  certy example.org --pem > ex.pem   the certificate as PEM");
        }

        public static void SimpleHexDump(byte[] bytes, string prefix = "", int bytesPerLine = 16)
        {
            if (bytes == null)
            {
                Console.WriteLine("<null>");
                return;
            }
            const string hex = "0123456789ABCDEF";
            for (int i = 0; i < bytes.Length; i += bytesPerLine)
            {
                var line = new StringBuilder(prefix);
                line.Append(i.ToString("X8")).Append("   ");
                var text = new StringBuilder();
                for (int j = 0; j < bytesPerLine; j++)
                {
                    if (j > 0 && j % 8 == 0)
                        line.Append(' ');
                    if (i + j < bytes.Length)
                    {
                        byte b = bytes[i + j];
                        line.Append(hex[b >> 4]).Append(hex[b & 0xF]).Append(' ');
                        text.Append(b < 32 || b > 126 ? '·' : (char)b);
                    }
                    else
                    {
                        line.Append("   ");
                    }
                }
                Console.WriteLine(line + " " + text);
            }
        }
    }
}
