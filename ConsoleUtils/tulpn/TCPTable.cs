using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace tulpn
{
    internal class TCPTable
    {
        // based on https://stackoverflow.com/a/577660

        public enum TCP_STATE : uint
        {
            DUMMY,
            MIB_TCP_STATE_CLOSED,
            MIB_TCP_STATE_LISTEN,
            MIB_TCP_STATE_SYN_SENT,
            MIB_TCP_STATE_SYN_RCVD,
            MIB_TCP_STATE_ESTAB,
            MIB_TCP_STATE_FIN_WAIT1,
            MIB_TCP_STATE_FIN_WAIT2,
            MIB_TCP_STATE_CLOSE_WAIT,
            MIB_TCP_STATE_CLOSING,
            MIB_TCP_STATE_LAST_ACK,
            MIB_TCP_STATE_TIME_WAIT,
            MIB_TCP_STATE_DELETE_TCB
        }

        public enum TCP_TABLE_CLASS : int
        {
            TCP_TABLE_BASIC_LISTENER,
            TCP_TABLE_BASIC_CONNECTIONS,
            TCP_TABLE_BASIC_ALL,
            TCP_TABLE_OWNER_PID_LISTENER,
            TCP_TABLE_OWNER_PID_CONNECTIONS,
            TCP_TABLE_OWNER_PID_ALL,
            TCP_TABLE_OWNER_MODULE_LISTENER,
            TCP_TABLE_OWNER_MODULE_CONNECTIONS,
            TCP_TABLE_OWNER_MODULE_ALL
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MIB_TCPROW_OWNER_PID
        {
            public TCP_STATE state;
            public uint localAddr;
            public byte localPort1;
            public byte localPort2;
            public byte localPort3;
            public byte localPort4;
            public uint remoteAddr;
            public byte remotePort1;
            public byte remotePort2;
            public byte remotePort3;
            public byte remotePort4;
            public int owningPid;

            public ushort LocalPort
            {
                get
                {
                    return BitConverter.ToUInt16(
                        new byte[2] { localPort2, localPort1 }, 0);
                }
            }

            public ushort RemotePort
            {
                get
                {
                    return BitConverter.ToUInt16(
                        new byte[2] { remotePort2, remotePort1 }, 0);
                }
            }

            public string RemoteIP { get { return IntToAddr(remoteAddr);  } }
            public string LocalIP { get { return IntToAddr(localAddr); } }
        }

        static string IntToAddr(uint address)
        {
            uint[] o = new uint[4] { (address & 0xFF000000) >> 24, (address & 0xFF0000) >> 16, (address & 0xFF00) >> 8, (address & 0xFF) };
            if (Environment.Is64BitProcess)
                return string.Format("{3}.{2}.{1}.{0}", o[0], o[1], o[2], o[3]);
            else
                return string.Format("{0}.{1}.{2}.{3}", o[0], o[1], o[2], o[3]);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MIB_TCPTABLE_OWNER_PID
        {
            public uint dwNumEntries;
            MIB_TCPROW_OWNER_PID table;
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedTcpTable(IntPtr pTcpTable,
            ref int dwOutBufLen,
            bool sort,
            int ipVersion,
            TCP_TABLE_CLASS tblClass,
            int reserved);

        public static MIB_TCPROW_OWNER_PID[] GetAllTcpConnections()
        {
            MIB_TCPROW_OWNER_PID[] tTable;
            int AF_INET = 2;    // IP_v4
            int buffSize = 0;

            // how much memory do we need?
            uint ret = GetExtendedTcpTable(IntPtr.Zero,
                ref buffSize,
                true,
                AF_INET,
                TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_ALL,
                0);
            if (ret != 0 && ret != 122) // 122 insufficient buffer size
                throw new Exception("bad ret on check " + ret);
            IntPtr buffTable = Marshal.AllocHGlobal(buffSize);

            try
            {
                ret = GetExtendedTcpTable(buffTable,
                    ref buffSize,
                    true,
                    AF_INET,
                    TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_ALL,
                    0);
                if (ret != 0)
                    throw new Exception("bad ret " + ret);

                // get the number of entries in the table
                MIB_TCPTABLE_OWNER_PID tab =
                    (MIB_TCPTABLE_OWNER_PID)Marshal.PtrToStructure(
                        buffTable,
                        typeof(MIB_TCPTABLE_OWNER_PID));
                IntPtr rowPtr = (IntPtr)((long)buffTable +
                    Marshal.SizeOf(tab.dwNumEntries));
                tTable = new MIB_TCPROW_OWNER_PID[tab.dwNumEntries];

                for (int i = 0; i < tab.dwNumEntries; i++)
                {
                    MIB_TCPROW_OWNER_PID tcpRow = (MIB_TCPROW_OWNER_PID)Marshal
                        .PtrToStructure(rowPtr, typeof(MIB_TCPROW_OWNER_PID));
                    tTable[i] = tcpRow;
                    // next entry
                    rowPtr = (IntPtr)((long)rowPtr + Marshal.SizeOf(tcpRow));
                }
            }
            finally
            {
                // Free the Memory
                Marshal.FreeHGlobal(buffTable);
            }
            return tTable;
        }

        /// <summary>The listening TCP ports of IPv4 and IPv6.</summary>
        public static List<(string Address, int Port, int Pid)> GetListeners()
        {
            var result = new List<(string, int, int)>();
            foreach (var row in GetAllTcpConnections())
                if (row.state == TCP_STATE.MIB_TCP_STATE_LISTEN)
                    result.Add((row.LocalIP, row.LocalPort, row.owningPid));

            const int AF_INET6 = 23;
            int size = 0;
            uint ret = GetExtendedTcpTable(IntPtr.Zero, ref size, true, AF_INET6, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_LISTENER, 0);
            if (ret != 0 && ret != 122) // no IPv6
                return result;

            size += 4096; // new ports since the first call
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                ret = GetExtendedTcpTable(buffer, ref size, true, AF_INET6, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_LISTENER, 0);
                if (ret != 0)
                    throw new System.ComponentModel.Win32Exception((int)ret);

                // MIB_TCP6ROW_OWNER_PID: address[16], scope, port, remote address[16], scope, port, state, pid
                const int rowSize = 56;
                int count = Marshal.ReadInt32(buffer);
                for (int i = 0; i < count; i++)
                {
                    int offset = 4 + i * rowSize;
                    byte[] address = new byte[16];
                    Marshal.Copy(buffer + offset, address, 0, 16);
                    int port = (Marshal.ReadByte(buffer, offset + 20) << 8) | Marshal.ReadByte(buffer, offset + 21);
                    result.Add(($"[{new System.Net.IPAddress(address)}]", port, Marshal.ReadInt32(buffer, offset + 52)));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return result;
        }
    }
}
