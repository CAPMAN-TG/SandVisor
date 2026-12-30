using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using static System.Buffers.Binary.BinaryPrimitives;

namespace SandVisor;

/// <summary>Local RFB 3.8 client. Only the QEMU child is admitted. No network server remains open.</summary>
public sealed class RemoteDisplay : IDisposable
{
    private readonly TcpClient tcp;
    private readonly NetworkStream stream;
    private readonly object imageGate=new(), writeGate=new();
    private byte[] pixels=[];
    private volatile bool closed;
    private volatile bool extendedResize;
    private long version;
    private int width,height;
    // Accumulate a bounding box until the single WPF consumer presents it.
    // A missing frame, changed consumer or resize forces a complete refresh.
    private int left,top,right,bottom;
    private long lastDrawn=-1;
    public readonly record struct DirtyArea(int X,int Y,int Width,int Height);
    private uint screen;
    private RemoteDisplay(TcpClient client){
        tcp=client;tcp.NoDelay=true;tcp.SendTimeout=1500;stream=tcp.GetStream();
    }
    public bool CanResize=>extendedResize;
    public int Width=>width;
    public int Height=>height;
    public long Version=>Interlocked.Read(ref version);
    public string? Error {get;private set;}
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(
        IntPtr buffer,ref int size,bool order,int family,int tableClass,int reserved);
    private static bool IsChild(TcpClient tcp,int pid){
        // Match the reverse end of this exact IPv4 loopback connection, including owner PID.
        int src=((IPEndPoint)tcp.Client.RemoteEndPoint!).Port,dst=((IPEndPoint)tcp.Client.LocalEndPoint!).Port;
        int size=0;GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,5,0);
        if(size<4 || size>64*1024*1024)return false;
        IntPtr buf=Marshal.AllocHGlobal(size);
        try{
            if(GetExtendedTcpTable(buf,ref size,false,2,5,0)!=0)return false;
            int count=Marshal.ReadInt32(buf);
            for(int i=0;i<count && 4+24*(i+1)<=size;i++){
                IntPtr p=buf+4+i*24;
                if(Marshal.ReadInt32(p,20)==pid && Marshal.ReadInt32(p,4)==0x0100007f &&
                   Marshal.ReadInt32(p,12)==0x0100007f &&
                   ReverseEndianness((ushort)Marshal.ReadInt16(p,8))==src &&
                   ReverseEndianness((ushort)Marshal.ReadInt16(p,16))==dst)return true;
            }
            return false;
        }finally{Marshal.FreeHGlobal(buf);}
    }
    internal static async Task<RemoteDisplay> Accept(TcpListener listener,int pid,CancellationToken ct){
        while(true){
            var client=await listener.AcceptTcpClientAsync(ct);
            if(!IsChild(client,pid)){client.Dispose();continue;}
            listener.Stop();
            var view=new RemoteDisplay(client);
            try{
                await view.Connect(ct);
                _=Task.Run(view.Loop);
                return view;
            }catch{view.Dispose();throw;}
        }
    }
    private async Task<byte[]> Read(int count,CancellationToken token=default){
        var b=new byte[count];
        await stream.ReadExactlyAsync(b,token);return b;
    }
    private void Send(ReadOnlySpan<byte> b){
        lock(writeGate){if(!closed)stream.Write(b);}
    }
    private void SetSize(int w,int h){
        if(w<=0||h<=0||w>8192||h>8192||w*h>16_777_216)
            throw new InvalidDataException("Invalid framebuffer size.");
        lock(imageGate){
            if(width==w&&height==h)return;
            pixels=new byte[checked(w*h*4)];width=w;height=h;
            left=top=0;right=w;bottom=h;
            Interlocked.Increment(ref version);
        }
    }
    private async Task Connect(CancellationToken ct){
        if(!(await Read(12,ct)).AsSpan().SequenceEqual("RFB 003.008\n"u8))
            throw new IOException("Expected RFB version 3.8 from QEMU.");
        Send("RFB 003.008\n"u8);
        int count=(await Read(1,ct))[0];
        if(count==0 || !Array.Exists(await Read(count,ct),v=>v==1))
            throw new IOException("QEMU did not offer a local console.");
        Send([1]);
        if(ReadUInt32BigEndian(await Read(4,ct))!=0)throw new IOException("Display handshake failed.");
        Send([1]);
        var init=await Read(24,ct);
        SetSize(U16(init,0),U16(init,2));
        var nameLength=ReadUInt32BigEndian(init.AsSpan(20));
        if(nameLength>4096)throw new IOException("Invalid display name.");
        await Read((int)nameLength,ct);
        // BGRX in memory, directly consumable by a Windows Bgr32 bitmap.
        Send([0,0,0,0,32,24,0,1,0,255,0,255,0,255,16,8,0,0,0,0]);
        int[] encodings=[0,-223,-308,-224];
        var enc=new byte[4+encodings.Length*4];
        enc[0]=2;enc[3]=(byte)encodings.Length;
        for(int i=0;i<encodings.Length;i++)WriteInt32BigEndian(enc.AsSpan(4+4*i),encodings[i]);
        Send(enc);
        Request(false);
    }
    private static int U16(byte[] b,int start)=>ReadUInt16BigEndian(b.AsSpan(start));
    private static void Put(Span<byte> b,int offset,int value)=>WriteUInt16BigEndian(b[offset..],checked((ushort)value));
    private void Request(bool incremental){
        Span<byte> b=stackalloc byte[10];b.Clear();b[0]=3;b[1]=incremental?(byte)1:(byte)0;
        Put(b,6,width);Put(b,8,height);Send(b);
    }
    private async Task Loop(){
        try{
            while(!closed){
                byte type=(await Read(1))[0];
                if(type==2)continue; // bell
                if(type==3){ // No host clipboard integration.
                    uint size=ReadUInt32BigEndian((await Read(7)).AsSpan(3));
                    if(size>1024*1024)throw new IOException("Clipboard message exceeds the viewer limit.");
                    await Read((int)size);continue;
                }
                if(type!=0)throw new IOException($"Unsupported display message {type}.");
                var h=await Read(3);int n=U16(h,1);
                bool full=false;
                for(int i=0;i<n;i++){
                    var head=await Read(12);
                    int x=U16(head,0),y=U16(head,2),w=U16(head,4),ht=U16(head,6);
                    int enc=ReadInt32BigEndian(head.AsSpan(8));
                    if(enc==-224)break;
                    if(enc==-223){SetSize(w,ht);full=true;continue;}
                    if(enc==-308){
                        byte screens=(await Read(4))[0];var layout=await Read(16*screens);
                        if(screens==1){screen=ReadUInt32BigEndian(layout);extendedResize=true;}
                        if(y==0){SetSize(w,ht);full=true;}
                        continue;
                    }
                    if(enc!=0 || x+w>width||y+ht>height)throw new IOException("Invalid raw framebuffer rectangle.");
                    if(w==0||ht==0)continue;
                    int bytes=checked(w*ht*4);
                    var data=ArrayPool<byte>.Shared.Rent(bytes);
                    try{
                        await stream.ReadExactlyAsync(data.AsMemory(0,bytes));
                        lock(imageGate){
                            for(int j=0;j<ht;j++)Buffer.BlockCopy(data,j*w*4,pixels,((y+j)*width+x)*4,w*4);
                            left=Math.Min(left,x);top=Math.Min(top,y);
                            right=Math.Max(right,x+w);bottom=Math.Max(bottom,y+ht);
                            Interlocked.Increment(ref version);
                        }
                    }finally{ArrayPool<byte>.Shared.Return(data);}
                }
                Request(!full);
            }
        }catch(Exception ex)when(ex is IOException or ObjectDisposedException or SocketException or InvalidDataException){
            if(!closed)Error=ex.Message;
        }finally{Dispose();}
    }

    public void Present(long shown,Action<int,int,byte[],long,DirtyArea> draw){
        lock(imageGate){
            if(shown==version || width==0||height==0)return;
            var dirty=shown<0||shown!=lastDrawn||left>=right||top>=bottom
                ?new DirtyArea(0,0,width,height)
                :new DirtyArea(left,top,right-left,bottom-top);
            draw(width,height,pixels,version,dirty);
            lastDrawn=version;left=width;top=height;right=bottom=0;
        }
    }
    public void Key(uint keysym,bool down){
        Span<byte> b=stackalloc byte[8];b.Clear();b[0]=4;b[1]=down?(byte)1:(byte)0;
        WriteUInt32BigEndian(b[4..],keysym);Send(b);
    }
    public void Mouse(int x,int y,byte buttons){
        Span<byte> b=stackalloc byte[6];
        b[0]=5;b[1]=buttons;Put(b,2,Math.Clamp(x,0,Math.Max(0,width-1)));Put(b,4,Math.Clamp(y,0,Math.Max(0,height-1)));Send(b);
    }
    public void Resize(int w,int h){
        if(!CanResize)throw new InvalidOperationException("This display offers scaling only.");
        if(w<320 || h<200 || w>4096 || h>2160)throw new ArgumentOutOfRangeException(nameof(w));
        Span<byte> b=stackalloc byte[24];b.Clear();
        b[0]=251;Put(b,2,w);Put(b,4,h);b[6]=1;
        WriteUInt32BigEndian(b[8..],screen);Put(b,16,w);Put(b,18,h);Send(b);
    }
    public void Dispose(){closed=true;tcp.Dispose();}
}
