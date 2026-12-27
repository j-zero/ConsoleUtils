using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using Pastel;
using System.Net;

[assembly: System.Reflection.AssemblyVersion("0.3.*")]
namespace subnet
{
    
    internal class subnet
    {
        static string defaultIP = "0.0.0.0";
        static string color1 = "#00b4d8";
        static string color2 = "#0077b6";
        static void ShowVersion()
        {
            string version_string = ("v" + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString());
            Console.WriteLine( @"         _           _   ".Pastel("#caf0f8"));
            Console.WriteLine( @" ___ _ _| |_ ___ ___| |_ ".Pastel("#90e0ef"));
            Console.WriteLine( @"|_ -| | | . |   | -_|  _|".Pastel("#00b4d8"));
            Console.WriteLine((@"|___|___|___|_|_|___|_| "  + version_string).Pastel("#0077b6"));
            
        }
        static void Main(string[] args)
        {
            uint ip = 0, mask = 0, net = 0, cidr = 0, bc = 0, start = 0, end = 0;
            uint[] ip_net = new uint[2];

            try
            {
                if (args.Length == 0 || (args.Length == 1 && args[0] == "--help"))
                {
                    ShowVersion();
                    Console.WriteLine("subnet is part of " + ConsoleHelper.GetVersionString(color1, color2));
                    ConsoleHelper.WriteError("\nUsage: subnet [/cidr|host-count|ip/cidr|ip/mask|ip host-count]");
                    Environment.Exit(1);
                }
                else if (args.Length == 1)
                {
                    if (args[0].Contains("/")) // Network
                    {
                        ip_net = getIpCidrFromNetString(args[0]);
                        ip = ip_net[0];
                        cidr = ip_net[1];
                        if (ip == 0)
                        {
                            if (cidr >= 0 && cidr < 8)
                                ip = addrToInt("0.0.0.0");
                            else if (cidr >= 8 && cidr < 12)
                                ip = addrToInt("10.0.0.0");
                            else if (cidr >= 12 && cidr < 16)
                                ip = addrToInt("172.16.0.0");
                            else if (cidr >= 16)
                                ip = addrToInt("192.168.0.0");
                            else
                                ip = addrToInt(defaultIP);
                        }

                    }
                    else if (args[0].All(char.IsDigit)) // Hostcount
                    {
                        
                        uint ips = uint.Parse(args[0]);
                        cidr = getCidrFromHostCount(uint.Parse(args[0]), true);
                        if (cidr >= 0 && cidr < 8)
                            ip = addrToInt("0.0.0.0");
                        else if (cidr >= 8 && cidr < 12)
                            ip = addrToInt("10.0.0.0");
                        else if (cidr >= 12 && cidr < 16)
                            ip = addrToInt("172.16.0.0");
                        else if (cidr >= 16)
                            ip = addrToInt("192.168.0.0");
                        else
                            ip = addrToInt(defaultIP);
                    }
                    else
                    {
                        ip_net = getIpCidrFromNetString(args[0]);
                        ip = ip_net[0];
                        cidr = ip_net[1];
                    }
                }
                else if (args.Length == 2)
                {
                    ip = addrToInt(args[0]);

                    if (args[1].All(char.IsDigit))
                    {
                        uint ips = uint.Parse(args[1]);
                        cidr = getCidrFromHostCount(ips, true);
                    }
                    else
                    {
                        cidr = getCidrFromSubnetMask(args[1]);
                    }
                }
                else
                {
                    ConsoleHelper.WriteError("wat?");
                    Environment.Exit(255);
                }


                //Color highlight = Color.LightSkyBlue;

                ShowVersion();
                Console.WriteLine();

                uint count = getInfosFromIp(ip, cidr, out mask, out net, out bc, out start, out end);

                var ipObj = System.Net.IPAddress.Parse(ip.ToString());
                string ipinfo = getNetworkInfoFromIP(ip);
                string mappedv6 = ipObj.MapToIPv6().ToString();
                var nextNet = bc + 1;
                var prevNet = net - 1;

                //Console.WriteLine($"{"CIDR:".Pastel(Color.White)}      {intToAddr(net)}{cidr.ToString().Pastel(highlight)}");
                //Console.WriteLine($"{"Mask:".Pastel(Color.White)}      {"/".Pastel(Color.White)}{cidr.ToString().Pastel(highlight)}, {intToAddr(mask)}");

                if (cidr != 32)
                {

                    Console.WriteLine($"{"Network".Pastel(color2)}:          {intToAddr(net).Pastel(color1)}{"/".Pastel(color2)}{cidr.ToString().Pastel(color1)} {"|".Pastel(ColorTheme.DarkText)} {intToAddr(mask)}");
                    Console.WriteLine($"{"Hosts".Pastel(color2)}:            {(cidr == 31 ? "2".Pastel(color1) + " (point-to-point, RFC 3021)" : $"{(count - 2).ToString().Pastel(color1)} ({count.ToString().Pastel(color2)}{" - 2".Pastel(ColorTheme.DarkText)})")} {"|".Pastel(ColorTheme.DarkText)} {intToAddr(start)} {"-".Pastel(color2)} {intToAddr(end)}");
                    Console.WriteLine($"{"Broadcast".Pastel(color2)}:        {intToAddr(bc)}");
                    Console.WriteLine();

                    if (!(net < prevNet))
                    {
                        count = getInfosFromIp(prevNet, cidr, out mask, out net, out bc, out start, out end);
                        Console.WriteLine($"{"Previous network".Pastel(color2)}: {intToAddr(net)}{"/".Pastel(color2)}{cidr} {"|".Pastel(ColorTheme.DarkText)} {intToAddr(start)} {"-".Pastel(color2)} {intToAddr(end)}");
                    }

                    if (nextNet > net)
                    {
                        count = getInfosFromIp(nextNet, cidr, out mask, out net, out bc, out start, out end);
                        Console.WriteLine($"{"Next network".Pastel(color2)}:     {intToAddr(nextNet)}{"/".Pastel(color2)}{cidr} {"|".Pastel(ColorTheme.DarkText)} {intToAddr(start)} {"-".Pastel(color2)} {intToAddr(end)}");
                    }
                }
                else
                {
                    //Console.WriteLine($"{"Hosts:".Pastel(Color.White)}            {"1".Pastel(color1)}");

                }

                if (net != 0 && cidr != 32)
                    Console.WriteLine();

                if (net != 0)
                {
                    Console.WriteLine($"{"IP".Pastel(color2)}:               {intToAddr(ip).Pastel(color1)} {("(" + ipinfo + ")").Pastel(ColorTheme.DarkText)}");
                    Console.WriteLine($"{"Other rep.".Pastel(color2)}:       {ip.ToString()}{",".Pastel(color2)} 0x{ip.ToString("X").ToLower()}{",".Pastel(color2)} { StringHelper.AddSeperator(Convert.ToString(ip, 2).PadLeft(32, '0'), ".", 8)}{",".Pastel(color2)} {getArpaStringFromIP(ip)}"); //, from 0x{start.ToString("X").ToLower()} - 0x{end.ToString("X").ToLower()}");
                    Console.WriteLine($"{"IPv6 conv.".Pastel(color2)}:       ::ffff:{StringHelper.AddSeperator(ip.ToString("X").ToLower(), ":", 4)}{",".Pastel(color2)} {mappedv6}");
                }





            }
            catch(Exception ex)
            {
                ConsoleHelper.WriteErrorTRex(ex.Message);
                Environment.Exit(1);
            }

        }

        static readonly (string Network, int Cidr, string Info)[] specialNetworks =
        {
            ("255.255.255.255", 32, "broadcast, 255.255.255.255/32, broadcast"),
            ("0.0.0.0", 8, "current network, 0.0.0.0/8, only valid as source, RFC 3232"),
            ("10.0.0.0", 8, "private, 10.0.0.0/8, private addresses, RFC 1918"),
            ("172.16.0.0", 12, "private, 172.16.0.0/12, private addresses, RFC 1918"),
            ("192.168.0.0", 16, "private, 192.168.0.0/16, private addresses, RFC 1918"),
            ("100.64.0.0", 10, "private, 100.64.0.0/10, carrier-grade NAT, RFC 6598"),
            ("127.0.0.0", 8, "localnet, 127.0.0.0/8, loopback addresses, RFC 3330"),
            ("169.254.0.0", 16, "zeroconf, 169.254.0.0/16, link-local addresses, RFC 3927"),
            ("192.0.0.0", 29, "reserved, 192.0.0.0/29, Dual-Stack Lite, RFC 6333"),
            ("192.0.0.0", 24, "reserved, 192.0.0.0/24, IETF Protocol Assignments, RFC 6890"),
            ("192.0.2.0", 24, "documentation, 192.0.2.0/24, documentation and examples (TEST-NET-1), RFC 5737"),
            ("198.51.100.0", 24, "documentation, 198.51.100.0/24, documentation and examples (TEST-NET-2), RFC 5737"),
            ("203.0.113.0", 24, "documentation, 203.0.113.0/24, documentation and examples (TEST-NET-3), RFC 5737"),
            ("192.88.99.0", 24, "reserved, 192.88.99.0/24, 6to4-Anycast, RFC 3068"),
            ("198.18.0.0", 15, "private, 198.18.0.0/15, network benchmark testing, RFC 2544"),
            ("233.252.0.0", 24, "documentation, 233.252.0.0/24, documentation and examples (MCAST-TEST-NET), RFC 5771"),
            ("224.0.0.0", 4, "multicast, 224.0.0.0/4, multicast, RFC 3171"),
            ("240.0.0.0", 4, "reserved, 240.0.0.0/4, Reserved for future use, RFC 3232"),
        };

        static string getNetworkInfoFromIP(uint ip)
        {
            // the smaller networks come before the ones that contain them
            foreach (var (network, cidr, info) in specialNetworks)
            {
                uint mask = 0xFFFFFFFF << (32 - cidr);
                if ((ip & mask) == (addrToInt(network) & mask))
                    return info;
            }

            return "public";
        }

        static string getArpaStringFromIP(uint address)
        {
            //4.3.2.1.in-addr.arpa
            uint[] o = new uint[4] { (address & 0xFF000000) >> 24, (address & 0xFF0000) >> 16, (address & 0xFF00) >> 8, (address & 0xFF) };
            return string.Format("{3}.{2}.{1}.{0}.in-addr.arpa", o[0], o[1], o[2], o[3]);
        }

        static uint addrToInt(string ip)
        {
            string[] s = ip.Split('.');
            if (s.Length != 4)
                throw new Exception($"Can't parse IPv4 \"{ip}\".");
            uint result = 0;
            foreach (string part in s)
            {
                if (!byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out byte octet))
                    throw new Exception($"Can't parse IPv4 \"{ip}\".");
                result = (result << 8) | octet;
            }
            return result;
        }

        static string intToAddr(uint address)
        {
            uint[] o = new uint[4] { (address & 0xFF000000) >> 24, (address & 0xFF0000) >> 16, (address & 0xFF00) >> 8, (address & 0xFF) };
            return string.Format("{0}.{1}.{2}.{3}", o[0], o[1], o[2], o[3]);
        }

        static uint getCidrFromSubnetMask(string mask)
        {
            uint n = addrToInt(mask);
            if ((~n & (~n + 1)) != 0) // the ones have to be in one block at the beginning
                throw new Exception($"\"{mask}\" is not a valid subnet mask.");
            uint c = 0;
            while (n != 0)
            {
                c += n & 1;
                n = n >> 1;
            }
            return c;
        }

        static uint getCidrFromHostCount(uint count, bool mustFit = false)
        {
            if (count == 0)
                throw new Exception("A network needs at least one host.");

            uint reserved = mustFit ? 2u : 0u; // network and broadcast address
            uint cidr = 32;
            while (cidr > 0 && (1UL << (int)(32 - cidr)) < (ulong)count + reserved)
                cidr--;
            return cidr;
        }

        static uint getInfosFromIp(uint ip, uint cidr, out uint mask, out uint net, out uint bc, out uint start, out uint end)
        {
            mask = 0xFFFFFFFF << 32 - (int)cidr;
            net = mask & ip;
            start = 0;
            end = 0;
            bc = net + (0xFFFFFFFF - mask);
            uint hostcount = (uint)Math.Pow(2, 32 - cidr);

            if (cidr == 31)
            {
                start = net;
                end = bc;
                
            }
            else if (cidr == 32)
            {
                start = ip;
                end = ip;
                hostcount = 1;
            }
            else if (cidr > 32)
            {
                    throw new Exception("Do you even understand subnets?");
            }
            else if(cidr > 32 || cidr < 1)
            {
                    throw new Exception("Invalid network!");
            }
            else
            {
                start = net + 1;
                end = bc - 1;
                //return hostcount;//getIpRangeFromString(start, end);
            }


            return hostcount;

        }

        static uint[] getIpCidrFromNetString(string net)
        {
            uint ip = 0;
            uint cidr = 0;
            string strCidr = "";
            string[] ipnet = net.Split('/');
            if (ipnet.Length < 2)
            {
                if(IPAddress.TryParse(ipnet[0], out IPAddress ipAddr))
                {
                    ip = addrToInt(ipnet[0]);
                    cidr = 32;
                }
                else
                    throw new Exception("No network given!");
                /*var isNumeric = uint.TryParse(ipnet[0], out cidr);
                if (isNumeric && cidr > 0 && cidr <= UInt32.MaxValue)
                {
                    ip = addrToInt("10.0.0.0");
                    strCidr = ipnet[0];
                }
                else*/

            }
            else {
                if (ipnet[0] != String.Empty)
                    ip = addrToInt(ipnet[0]);
                else
                    ip = addrToInt(defaultIP);

                strCidr = ipnet[1];
            }

            if (cidr == 0)
            {
                if (strCidr.All(char.IsDigit))
                {
                    cidr = uint.Parse(strCidr);
                }
                else
                {
                    cidr = getCidrFromSubnetMask(strCidr);
                }
            }
            //
            
            return new uint[] { ip, cidr };
        }

        static string[] getIpRangeFromString(uint ipStart, uint ipEnd)
        {
            List<string> result = new List<string>();

            uint start = ipStart;
            uint end = ipEnd;

            uint current = start;
            while (current <= end)
            {
                string a = intToAddr(current);
                result.Add(a);
                current++;
            }

            return result.ToArray();
        }

    }
}
