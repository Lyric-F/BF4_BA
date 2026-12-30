using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BattleAssistant;

// A self-contained invitation. The endpoint is public information to the recipient.
// The checksum only detects copying mistakes. EasyTier authenticates the separate secret.
internal sealed record RoomCode(IPAddress Address, ushort GamePort, uint Id, byte Subnet)
{
    public const int Port=24901;
    public string Network=>$"BF4-BA-{Id:X8}";
    public string Prefix=>$"10.211.{Subnet}.";
    public string Host=>Prefix+"1";
    public string Endpoint=>Address.AddressFamily==AddressFamily.InterNetworkV6?$"[{Address}]":Address.ToString();
    public bool IsLan=>IsPrivate(Address);
    public static bool IsPrivate(IPAddress ip){
        var b=ip.GetAddressBytes();
        return b.Length==4&&(b[0]==10||b[0]==172&&b[1] is >=16 and <=31||b[0]==192&&b[1]==168);
    }
    public static bool Valid(IPAddress ip){
        var b=ip.GetAddressBytes();
        if(b.Length==16)return (b[0]&0xe0)==0x20 && !ip.IsIPv6Teredo && ip.ScopeId==0 &&
            !(b[0]==0x20&&b[1]==1&&b[2]==13&&b[3]==184);
        return b[0] is >0 and <224 and not 127 && !(b[0]==169&&b[1]==254) &&
            !(b[0]==100&&b[1] is >=64 and <=127) && !(b[0]==198&&b[1] is 18 or 19) &&
            !(b[0]==192&&b[1]==0&&b[2] is 0 or 2) && !(b[0]==198&&b[1]==51&&b[2]==100) &&
            !(b[0]==203&&b[1]==0&&b[2]==113) && b[3]!=255;
    }
    public static string Password(){
        const string symbols="abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        string s;
        do{s=RandomNumberGenerator.GetString(symbols,20);}while(!s.Any(char.IsDigit)||!s.Any(char.IsLetter));
        return s;
    }
    public static void CheckPassword(string value){
        if(!Regex.IsMatch(value,@"\A[a-zA-Z0-9]{20}\z")||!value.Any(char.IsDigit)||!value.Any(char.IsLetter))
            throw new ArgumentException("请输入完整的 20 位房间密码，请保留大小写。");
    }
    public static RoomCode Create(IPAddress ip,int gamePort){
        if(!Valid(ip)||gamePort is <1024 or >65535)throw new ArgumentException("房间地址或游戏端口无效。");
        for(byte subnet=49;subnet<=90;subnet++){
            var code=new RoomCode(ip,(ushort)gamePort,BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)),subnet);
            if(!code.Conflict())return code;
        }
        throw new IOException("房间地址段已被其他网络占用，请先断开冲突的虚拟网卡。");
    }
    public bool Conflict()=>Address.ToString().StartsWith(Prefix,StringComparison.Ordinal) ||
        NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
        .Any(n=>n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.ToString().StartsWith(Prefix,StringComparison.Ordinal)));

    public string Encode(){
        var addr=Address.GetAddressBytes();
        var data=new byte[addr.Length+10];
        addr.CopyTo(data,0);
        var tail=data.AsSpan(addr.Length);
        BinaryPrimitives.WriteUInt16BigEndian(tail,GamePort);
        BinaryPrimitives.WriteUInt32BigEndian(tail[2..],Id);
        tail[6]=Subnet;
        SHA256.HashData(data.AsSpan(0,data.Length-3)).AsSpan(0,3).CopyTo(tail[7..]);
        return "BA1-"+Convert.ToBase64String(data).TrimEnd('=').Replace('+','-').Replace('/','_');
    }
    public static RoomCode Parse(string input){
        var s=input.Trim();
        var bad=new FormatException("房间号不完整或已损坏，请重新复制服主发来的房间号。");
        if(!Regex.IsMatch(s,@"\ABA1-(?:[a-zA-Z0-9_-]{19}|[a-zA-Z0-9_-]{35})\z"))throw bad;
        var data=Convert.FromBase64String(s[4..].Replace('-','+').Replace('_','/')+"=");
        var tail=data.AsSpan(data.Length-10);
        var result=new RoomCode(new IPAddress(data.AsSpan(0,data.Length-10)),
            BinaryPrimitives.ReadUInt16BigEndian(tail),BinaryPrimitives.ReadUInt32BigEndian(tail[2..]),tail[6]);
        if(result.Encode()!=s||result.Subnet is <49 or >90||result.GamePort<1024||!Valid(result.Address))throw bad;
        return result;
    }
}
internal record RoomRequest(bool Hosting,string Code,string Secret,string LocalAddress,bool MapRouter,int GamePort);
internal record RoomUpdate(string State,string Text,string Code="",string LocalIp="",int Members=0);
internal record RoomAddress(IPAddress Address,string Name)
{
    public string Label=>Name+"    "+Address;
    public static List<RoomAddress> Available()=>NetworkInterface.GetAllNetworkInterfaces()
        .Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
            &&!Regex.IsMatch(n.Name+" "+n.Description,"Radmin|Famatech|EasyTier|BF4_BA|VirtualBox|VMware|Hyper-V|Wintun|TAP-Windows",RegexOptions.IgnoreCase))
        .SelectMany(n=>n.GetIPProperties().UnicastAddresses
            .Where(u=>u.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred&&RoomCode.Valid(u.Address))
            .Select(u=>new RoomAddress(u.Address,n.Name)))
        .OrderBy(x=>RoomCode.IsPrivate(x.Address)?2:x.Address.AddressFamily==AddressFamily.InterNetwork?0:1).ToList();
}
