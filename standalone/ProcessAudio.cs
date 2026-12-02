// Added 2026-12-01. Apache-2.0. Windows process-loopback interop.
using System.Runtime.InteropServices;
using System.IO;
namespace WzdCaptions;

public sealed class ProcessAudio : IDisposable
{
    const string Device = "VAD\\Process_Loopback";
    IAudioClient? client;
    IAudioCaptureClient? capture;
    CancellationTokenSource stop = new();
    Task? reader;
    int disposed;
    public long Bytes { get; private set; }
    public event Action<byte[]>? Data;
    public event Action<Exception>? Failed;
    public async Task Start(uint pid,bool exclude=false)
    {
        client = await Task.Run(async () => {
            var activation = Marshal.AllocHGlobal(12);
            var variant = Marshal.AllocHGlobal(24);
            var handler = new Completion();
            IActivateAudioInterfaceAsyncOperation? operation = null;
            try {
                Marshal.WriteInt32(activation, 0, 1); // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
                Marshal.WriteInt32(activation, 4, checked((int)pid));
                Marshal.WriteInt32(activation, 8, exclude?1:0); // INCLUDE_TARGET_PROCESS_TREE
                for(int i=0;i<24;i++) Marshal.WriteByte(variant,i,0);
                Marshal.WriteInt16(variant,0,65); // VT_BLOB
                Marshal.WriteInt32(variant,8,12); Marshal.WriteIntPtr(variant,16,activation);
                var iid = typeof(IAudioClient).GUID;
                Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(Device,ref iid,variant,handler,out operation));
                // Preserve callback storage until Windows completes; the OS holds the callback CCW.
                return (IAudioClient)await handler.Result.Task;
            } finally { GC.KeepAlive(operation); GC.KeepAlive(handler); Marshal.FreeHGlobal(variant);Marshal.FreeHGlobal(activation); }
        });
        await Task.Run(()=>{
        var format = new WaveFormat { Tag=1, Channels=1, SampleRate=16000, BytesPerSecond=32000, BlockAlign=2, Bits=16, Extra=0 };
        Marshal.ThrowExceptionForHR(client.Initialize(0, 0x00020000, 2000000, 0, ref format, IntPtr.Zero));
        var service = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref service,out var obj));
        capture = (IAudioCaptureClient)obj;
        Marshal.ThrowExceptionForHR(client.Start());
        reader = Task.Run(async () => {
            try {
                while(!stop.IsCancellationRequested) {
                    Marshal.ThrowExceptionForHR(capture.GetNextPacketSize(out var frames));
                    while(frames>0&&!stop.IsCancellationRequested) {
                        Marshal.ThrowExceptionForHR(capture.GetBuffer(out var ptr,out var count,out var flags,out _,out _));
                        try {
                            var bytes = new byte[count*2];
                            if((flags&2)==0) Marshal.Copy(ptr,bytes,0,bytes.Length);
                            Bytes += bytes.Length; Data?.Invoke(bytes);
                        } finally { Marshal.ThrowExceptionForHR(capture.ReleaseBuffer(count)); }
                        Marshal.ThrowExceptionForHR(capture.GetNextPacketSize(out frames));
                    }
                    await Task.Delay(10,stop.Token);
                }
            } catch(OperationCanceledException) {} catch(Exception e) { Failed?.Invoke(e); }
        });
        });
    }
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        stop.Cancel();
        try { reader?.GetAwaiter().GetResult(); } catch(OperationCanceledException) {}
        // The activated WASAPI interfaces belong to the MTA; do not re-query them from the UI STA.
        Task.Run(()=>{
            try { if(client!=null)Marshal.ThrowExceptionForHR(client.Stop()); }
            finally { if(capture!=null)Marshal.ReleaseComObject(capture);if(client!=null)Marshal.ReleaseComObject(client); }
        }).GetAwaiter().GetResult();
        capture=null; client=null; stop.Dispose();
    }
    [DllImport("Mmdevapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int ActivateAudioInterfaceAsync(string path,ref Guid iid,IntPtr activation,[MarshalAs(UnmanagedType.Interface)] IActivateAudioInterfaceCompletionHandler handler,out IActivateAudioInterfaceAsyncOperation operation);
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct WaveFormat { public ushort Tag,Channels; public uint SampleRate,BytesPerSecond; public ushort BlockAlign,Bits,Extra; }
    [ComVisible(true),Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IActivateAudioInterfaceCompletionHandler { [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation); }
    [ComVisible(true),Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAgileObject {}
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public class Completion : IActivateAudioInterfaceCompletionHandler,IAgileObject {
        public TaskCompletionSource<object> Result=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation) {
            try { Marshal.ThrowExceptionForHR(operation.GetActivateResult(out var hr,out var obj));Marshal.ThrowExceptionForHR(hr);Result.TrySetResult(obj); }
            catch(Exception e) { Result.TrySetException(e); } return 0;
        }
    }
    [ComImport,Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IActivateAudioInterfaceAsyncOperation { [PreserveSig] int GetActivateResult(out int result,[MarshalAs(UnmanagedType.IUnknown)] out object activated); }
    [ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient {
        [PreserveSig] int Initialize(int mode,uint flags,long duration,long periodicity,ref WaveFormat format,IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int mode,ref WaveFormat format,out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal,out long minimum);
        [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)] out object obj);
    }
    [ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient {
        [PreserveSig] int GetBuffer(out IntPtr data,out uint frames,out uint flags,out ulong device,out ulong qpc);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
