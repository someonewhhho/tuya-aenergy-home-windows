using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

internal sealed class JbdBleClient : IDisposable
{
    internal static string Address {get{return HardwareOptions.Load().JbdAddress;}}
    private BluetoothLEDevice device;
    private GattDeviceService service;
    private GattSession session;
    private GattCharacteristic rx,tx;
    private readonly object gate=new object();
    private readonly List<byte> buffer=new List<byte>();
    private TaskCompletionSource<byte[]> pending;
    private bool attached;
    private static readonly MethodInfo asTask=typeof(System.WindowsRuntimeSystemExtensions).GetMethods().First(m=>m.Name=="AsTask"&&m.IsGenericMethod&&m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType.Name=="IAsyncOperation`1");
    private static async Task<T> Await<T>(object operation,CancellationToken token)
    {
        var task=(Task<T>)asTask.MakeGenericMethod(typeof(T)).Invoke(null,new[]{operation});
        if(await Task.WhenAny(task,Task.Delay(15000,token)).ConfigureAwait(false)!=task){token.ThrowIfCancellationRequested();throw new TimeoutException("JBD: Bluetooth не отвечает");}
        return await task.ConfigureAwait(false);
    }
    internal async Task Connect(CancellationToken token)
    {
        await BleDiscoveryGate.Gate.WaitAsync(token).ConfigureAwait(false);
        try{await ConnectCore(token).ConfigureAwait(false);}finally{BleDiscoveryGate.Gate.Release();}
    }
    private async Task ConnectCore(CancellationToken token)
    {
        device=await Await<BluetoothLEDevice>(BluetoothLEDevice.FromBluetoothAddressAsync(Convert.ToUInt64(Address,16)),token).ConfigureAwait(false);
        if(device==null)throw new IOException("JBD не найдена");
        var services=await Await<GattDeviceServicesResult>(device.GetGattServicesForUuidAsync(new Guid("0000ff00-0000-1000-8000-00805f9b34fb"),BluetoothCacheMode.Cached),token).ConfigureAwait(false);
        if(services.Status!=GattCommunicationStatus.Success||services.Services.Count==0)
            services=await Await<GattDeviceServicesResult>(device.GetGattServicesForUuidAsync(new Guid("0000ff00-0000-1000-8000-00805f9b34fb"),BluetoothCacheMode.Uncached),token).ConfigureAwait(false);
        if(services.Status!=GattCommunicationStatus.Success||services.Services.Count==0)throw new IOException("JBD: служба недоступна · "+services.Status);
        service=services.Services[0];
        var opened=await Await<GattOpenStatus>(service.OpenAsync(GattSharingMode.SharedReadAndWrite),token).ConfigureAwait(false);
        if(opened!=GattOpenStatus.Success&&opened!=GattOpenStatus.AlreadyOpened)throw new IOException("JBD: открытие службы · "+opened);
        session=service.Session;if(session.CanMaintainConnection)session.MaintainConnection=true;
        var chars=await Await<GattCharacteristicsResult>(service.GetCharacteristicsAsync(BluetoothCacheMode.Cached),token).ConfigureAwait(false);
        if(chars.Status!=GattCommunicationStatus.Success||chars.Characteristics.Count==0)
            chars=await Await<GattCharacteristicsResult>(service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached),token).ConfigureAwait(false);
        if(chars.Status!=GattCommunicationStatus.Success)throw new IOException("JBD: каналы недоступны · "+chars.Status);
        rx=chars.Characteristics.FirstOrDefault(c=>c.Uuid==new Guid("0000ff01-0000-1000-8000-00805f9b34fb"));
        tx=chars.Characteristics.FirstOrDefault(c=>c.Uuid==new Guid("0000ff02-0000-1000-8000-00805f9b34fb"));
        if(rx==null||tx==null)throw new IOException("JBD: не найдены каналы чтения");
        rx.ValueChanged+=Received;attached=true;
        var result=await Await<GattCommunicationStatus>(rx.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify),token).ConfigureAwait(false);
        if(result!=GattCommunicationStatus.Success)throw new IOException("JBD: уведомления недоступны");
    }
    private void Received(GattCharacteristic sender,GattValueChangedEventArgs args)
    {
        try {
            var bytes=new byte[args.CharacteristicValue.Length];using(var reader=DataReader.FromBuffer(args.CharacteristicValue))reader.ReadBytes(bytes);
            lock(gate){
                if(pending==null)return;
                buffer.AddRange(bytes);
                if(buffer.Count>512){pending.TrySetException(new InvalidDataException("JBD: слишком длинный ответ"));return;}
                while(buffer.Count>0&&buffer[0]!=0xDD)buffer.RemoveAt(0);
                if(buffer.Count<4)return;
                int length=buffer[3]+7;
                if(buffer.Count>=length)pending.TrySetResult(buffer.Take(length).ToArray());
            }
        }catch(Exception e){lock(gate){if(pending!=null)pending.TrySetException(e);}}
    }
    internal async Task<InverterSample> Read(CancellationToken token)
    {
        TaskCompletionSource<byte[]> completion;
        lock(gate){buffer.Clear();pending=completion=new TaskCompletionSource<byte[]>();}
        try{
            // Fixed JBD A5 register03 read; no parameter/control/firmware write support.
            using(var writer=new DataWriter()){
                writer.WriteBytes(new byte[]{0xDD,0xA5,0x03,0x00,0xFF,0xFD,0x77});
                var result=await Await<GattCommunicationStatus>(tx.WriteValueAsync(writer.DetachBuffer(),GattWriteOption.WriteWithoutResponse),token).ConfigureAwait(false);
                if(result!=GattCommunicationStatus.Success)throw new IOException("JBD: запрос не отправлен");
            }
            if(await Task.WhenAny(completion.Task,Task.Delay(6000,token)).ConfigureAwait(false)!=completion.Task){token.ThrowIfCancellationRequested();throw new TimeoutException("JBD не ответила");}
            return Decode(await completion.Task.ConfigureAwait(false),DateTime.UtcNow);
        }finally{lock(gate){pending=null;buffer.Clear();}}
    }
    internal static InverterSample Decode(byte[] frame,DateTime time)
    {
        if(frame.Length<30||frame[0]!=0xDD||frame[1]!=3||frame[2]!=0||frame.Length!=frame[3]+7||frame[frame.Length-1]!=0x77||frame[3]<23)throw new InvalidDataException("JBD: некорректный ответ");
        int sum=0;for(int i=2;i<frame.Length-3;i++)sum+=frame[i];
        if(((-sum)&65535)!=(frame[frame.Length-3]<<8|frame[frame.Length-2]))throw new InvalidDataException("JBD: ошибка контрольной суммы");
        Func<int,int> word=i=>(frame[4+i]<<8)|frame[5+i];
        double volts=word(0)/100.0,current=(short)word(2)/100.0,remaining=word(4)/100.0,full=word(6)/100.0;int soc=frame[23];
        if(volts<1||volts>100||full<=0||remaining>full*1.05||soc>100||Math.Abs(remaining/full*100-soc)>6)throw new InvalidDataException("JBD: несогласованные показания");
        return new InverterSample {Command="JBMS",TimeUtc=time,Response=string.Join(" ",new[]{volts,current,remaining,full,(double)soc,(double)word(8)}.Select(v=>v.ToString("0.##",CultureInfo.InvariantCulture)))};
    }
    internal static bool Fresh(IDictionary<string,InverterSample> samples)
    {
        InverterSample sample;return samples.TryGetValue("JBMS",out sample)&&(DateTime.UtcNow-sample.TimeUtc).TotalSeconds<=15&&sample.TimeUtc<=DateTime.UtcNow.AddSeconds(5);
    }
    internal static int SelfTest()
    {
        byte[] frame=InverterConnection.Hex("DD0300231467FE670E462710000B342300000000000000240310060B8B0B930B760B750B730B76F99F77");
        var data=new Dictionary<string,InverterSample>{{"JBMS",Decode(frame,DateTime.UtcNow)}};
        if(InverterCards.Read(data,"JBMS",2)!=36.54||InverterCards.Read(data,"JBMS",1)!=-4.09)return 1;
        frame[6]^=1;try{Decode(frame,DateTime.UtcNow);return 2;}catch(InvalidDataException){}
        if(InverterCards.Read(data,"HBAT",1)!=52.23||InverterCards.Read(data,"HBAT",4)!=4.09)return 3;
        data["JBMS"].TimeUtc=DateTime.UtcNow.AddSeconds(-20);if(Fresh(data)||InverterCards.Read(data,"HBAT",1).HasValue)return 4;
        data["HBAT"]=new InverterSample {Command="HBAT",Response="(4 52.1 36 0 4",TimeUtc=DateTime.UtcNow};
        if(InverterCards.Read(data,"HBAT",1)!=52.1||InverterCards.Read(data,"HBAT",4)!=4)return 5;
        return 0;
    }
    public void Dispose()
    {
        if(rx!=null&&attached){try{rx.ValueChanged-=Received;}catch{}}
        lock(gate){if(pending!=null)pending.TrySetCanceled();pending=null;}
        if(session!=null){try{if(session.CanMaintainConnection)session.MaintainConnection=false;session.Dispose();}catch{}}
        if(service!=null){try{service.Dispose();}catch{}}
        if(device!=null){try{device.Dispose();}catch{}}
    }
}

internal static class LiveSourceCheck
{
    private static string DirectoryPath {get{var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"--source-check");return index>=0&&index+1<args.Length?args[index+1]:null;}}
    internal static void Sample(InverterSample sample){if(sample.Command!="JBMS"&&sample.Command!="HOP"&&sample.Command!="HGRID")return;var dir=DirectoryPath;if(dir==null)return;try{AppStorage.WriteText(Path.Combine(dir,sample.Command+".json"),new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(sample));}catch{}}
    internal static void State(string text){var dir=DirectoryPath;if(dir==null)return;try{AppStorage.WriteText(Path.Combine(dir,"state.txt"),DateTime.UtcNow.ToString("o")+" "+text);}catch{}}
}

internal static class BleDiscoveryGate { internal static readonly SemaphoreSlim Gate=new SemaphoreSlim(1,1); }
