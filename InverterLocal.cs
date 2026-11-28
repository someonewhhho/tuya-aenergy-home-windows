using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

internal sealed class InverterConnection
{
    public string Address { get; set; }
    public string Key { get; set; }
    public string IV { get; set; }
    private static readonly string StorePath = AppStorage.FilePath("inverter-local.dat");
    internal void Validate()
    {
        if (Hex(Address).Length != 6 || Hex(Key).Length != 16 || Hex(IV).Length != 16)
            throw new ArgumentException("Нужны BLE-адрес, ключ AES из 32 HEX-символов и IV из 32 HEX-символов.");
    }
    internal static byte[] Hex(string text)
    {
        text = (text ?? "").Replace(":", "").Replace("-", "").Replace(" ", "");
        if (text.Length % 2 != 0) throw new FormatException("Нечётная длина HEX-строки.");
        var bytes = new byte[text.Length / 2];
        for (int i = 0; i < bytes.Length; i++) bytes[i] = byte.Parse(text.Substring(i * 2, 2), NumberStyles.HexNumber);
        return bytes;
    }
    internal void Save()
    {
        Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath));
        var plain = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
        AppStorage.WriteBytes(StorePath, AppStorage.Protect(plain));
        Array.Clear(plain, 0, plain.Length);
    }
    internal static InverterConnection Load()
    {
        if (!File.Exists(StorePath)) return null;
        var plain = AppStorage.Unprotect(File.ReadAllBytes(StorePath));
        try
        {
            var settings = new JavaScriptSerializer().Deserialize<InverterConnection>(Encoding.UTF8.GetString(plain));
            settings.Validate();
            return settings;
        }
        finally { Array.Clear(plain, 0, plain.Length); }
    }
}

internal sealed class InverterSample
{
    public string Command { get; set; }
    public string Response { get; set; }
    public DateTime TimeUtc { get; set; }
}

internal static class InverterConnectionErrors
{
    internal static string Describe(Exception error)
    {
        while ((error is AggregateException || error is TargetInvocationException) && error.InnerException != null) error = error.InnerException;
        if (error is OperationCanceledException || unchecked((uint)error.HResult) == 0x800704C7)
            return "Bluetooth-соединение с RWB1 прервалось.";
        if (error is TimeoutException) return "RWB1 не отвечает по Bluetooth.";
        if (error.Message.Contains("AccessDenied")) return "Windows не открыл Bluetooth-каналы RWB1. Проверьте другие подключения к модулю.";
        return error.Message;
    }
    internal static void Log(string stage, Exception error)
    {
        try
        {
            var folder = AppStorage.Root;
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "inverter-diagnostics.log");
            if (File.Exists(path) && new FileInfo(path).Length > 512000) File.WriteAllText(path, "");
            File.AppendAllText(path, DateTimeOffset.Now.ToString("o") + " " + stage + " " + error.GetType().Name + " 0x" + error.HResult.ToString("X8") + " " + error.Message + Environment.NewLine);
        }
        catch { }
    }
}

internal sealed class InverterField
{
    internal string Name, Value;
    internal bool Known;
    internal InverterField(string name, string value, bool known) { Name = name; Value = value; Known = known; }
}

internal static class InverterProtocol
{
    // Only these observed read commands can reach the GATT write channel.
    internal static readonly string[] Commands = {
        "HOP", "HBAT", "HGRID", "HPV", "HTEMP", "HSTS", "HBMS1", "HBMS2", "HBMS3",
        "HGEN", "HPVB", "HEEP1", "HEEP2", "QPRTL", "HIMSG1"
    };
    internal static string Category(string command)
    {
        switch (command)
        {
            case "HOP": case "HGRID": case "HSTS": return "Выход и сеть";
            case "HBAT": case "JBMS": case "HBMS1": case "HBMS2": case "HBMS3": return "Батарея и BMS";
            case "HPV": case "HPVB": case "HGEN": return "Солнечные панели";
            case "HTEMP": return "Температуры";
            case "HEEP1": case "HEEP2": return "Прочитанные настройки";
            default: return "Устройство";
        }
    }
    internal static byte[] Encrypt(InverterConnection settings, string command)
    {
        if (!Commands.Contains(command)) throw new ArgumentException("Команда не входит в список чтения.");
        var request = new Dictionary<string, object> {
            { "CID", 30024 }, { "PL", new Dictionary<string, object> {
                { "Req", BitConverter.ToString(Encoding.ASCII.GetBytes(command + "\r")).Replace("-", "") },
                { "Uart", new Dictionary<string, object> { { "BaudRate", 2400 }, { "DataBit", 8 }, { "ParityBit", "NONE" }, { "StopBit", 1 } } },
                { "CmdType", "gatherSingleDevProps" }, { "CmdNo", "PC01" }
            } }
        };
        var plain = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(request));
        byte[] encrypted;
        using (var aes = Aes.Create())
        {
            aes.Key = InverterConnection.Hex(settings.Key); aes.IV = InverterConnection.Hex(settings.IV);
            aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.Zeros;
            using (var transform = aes.CreateEncryptor()) encrypted = transform.TransformFinalBlock(plain, 0, plain.Length);
        }
        return Encoding.ASCII.GetBytes(Convert.ToBase64String(encrypted));
    }
    internal static string Decrypt(InverterConnection settings, byte[] payload)
    {
        var cipher = Convert.FromBase64String(Encoding.ASCII.GetString(payload));
        using (var aes = Aes.Create())
        {
            aes.Key = InverterConnection.Hex(settings.Key); aes.IV = InverterConnection.Hex(settings.IV);
            aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.None;
            using (var transform = aes.CreateDecryptor())
                return Encoding.UTF8.GetString(transform.TransformFinalBlock(cipher, 0, cipher.Length)).TrimEnd('\0');
        }
    }
    internal static string DecodeResponse(InverterConnection settings, byte[] payload)
    {
        var obj = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Decrypt(settings, payload));
        if (Convert.ToInt32(obj["CID"], CultureInfo.InvariantCulture) != 30025)
            throw new InvalidDataException("Получен ответ другого типа.");
        var code = Convert.ToInt32(obj["RC"], CultureInfo.InvariantCulture);
        if (code != 0) throw new InvalidDataException("RWB1 отклонил чтение, код " + code + ".");
        var pl = obj["PL"] as Dictionary<string, object>;
        if (pl == null || !pl.ContainsKey("Rsp")) throw new InvalidDataException("В ответе отсутствуют показания.");
        var response = Encoding.ASCII.GetString(InverterConnection.Hex(Convert.ToString(pl["Rsp"], CultureInfo.InvariantCulture)));
        if (!response.StartsWith("(") || !response.EndsWith("\r")) throw new InvalidDataException("Неполный ответ инвертора.");
        return response.TrimEnd('\r');
    }
    internal static IEnumerable<byte[]> Fragments(byte[] payload, int size = 17)
    {
        if (size < 17 || size > 230) throw new ArgumentOutOfRangeException("size");
        int count = (payload.Length + size - 1) / size;
        if (count > 255) throw new InvalidDataException("Слишком длинный запрос.");
        for (int i = 0; i < count; i++)
        {
            int length = Math.Min(size, payload.Length - i * size);
            var fragment = new byte[length + 3];
            fragment[0] = (byte)(i + 1); fragment[1] = (byte)count; fragment[2] = (byte)length;
            System.Buffer.BlockCopy(payload, i * size, fragment, 3, length);
            yield return fragment;
        }
    }
    private static string[] Tokens(string response) { return response.TrimStart('(').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); }
    private static InverterField Field(string[] tokens, int index, string label, string unit)
    {
        string raw = tokens[index]; double value;
        return new InverterField(label, double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            ? value.ToString(unit=="Вт"?"0":"0.###", CultureInfo.CurrentCulture) + (unit.Length == 0 ? "" : " " + unit) : raw, true);
    }
    internal static List<InverterField> Fields(string command, string response)
    {
        var tokens = Tokens(response);
        var result = new List<InverterField>();
        for (int i = 0; i < tokens.Length; i++)
        {
            string label = null, unit = "";
            switch (command)
            {
                case "HOP":
                    if (i < 5) { label = new[] { "Напряжение выхода", "Частота выхода", "Полная мощность выхода", "Активная мощность выхода", "Нагрузка" }[i]; unit = new[] { "В", "Гц", "ВА", "Вт", "%" }[i]; }
                    break;
                case "HGRID":
                    if (i < 2) { label = i == 0 ? "Напряжение сети" : "Частота сети"; unit = i == 0 ? "В" : "Гц"; }
                    // SoT's own parser separates the sign from the grid power.
                    if (i == 6) { label = "Мощность сети (знаковое поле)"; unit = "Вт"; }
                    break;
                case "HBAT":
                    if (i < 5) { label = new[] { "Число батарей последовательно (поле SoT)", "Напряжение батареи", "Заряд батареи", "Ток заряда батареи", "Ток разряда батареи" }[i]; unit = new[] { "", "В", "%", "А", "А" }[i]; }
                    break;
                case "HPV":
                    if (i < 3) { label = new[] { "Напряжение PV", "Ток PV", "Мощность PV" }[i]; unit = new[] { "В", "А", "Вт" }[i]; }
                    break;
                case "HTEMP": if (i == 0) { label = "Температура PV"; unit = "°C"; } break;
                case "HGEN":
                    if (i < 6) { label = new[] { "Дата счётчиков (как сообщил инвертор)", "Время счётчиков", "Выработка за день", "Выработка за месяц", "Выработка за год", "Выработка всего" }[i]; unit = i >= 2 ? "кВт·ч" : ""; }
                    break;
                case "HBMS2":
                    if (i < 2) { label = i == 0 ? "Остаточная ёмкость BMS (поле SoT)" : "Номинальная ёмкость BMS (поле SoT)"; unit = "А·ч"; }
                    break;
                case "HBMS3":
                    if (i < 16) { label = "Напряжение ячейки " + (i + 1) + " (поле SoT)"; unit = "мВ"; }
                    break;
                case "HIMSG1": if (i < 2) label = i == 0 ? "Версия ПО инвертора (исходное поле)" : "Дата ПО (исходное поле)"; break;
                case "QPRTL": if (i == 0) label = "Идентификатор протокола"; break;
            }
            if (label == null) result.Add(new InverterField("Поле " + (i + 1) + " · назначение не расшифровано", tokens[i], false));
            else if ((command == "HGEN" && i < 2) || command == "HIMSG1" || command == "QPRTL") result.Add(new InverterField(label, tokens[i], true));
            else result.Add(Field(tokens, i, label, unit));
        }
        // Fixed positions come from the history parser returned to this SoT installation.
        // Raw token fields above remain available, including all packed flags.
        if (command == "HEEP1")
        {
            AddSlice(result, response, "Приоритет источника выхода (код)", 1, 2, "");
            AddSlice(result, response, "Максимальный ток заряда", 3, 6, "А");
            AddSlice(result, response, "Тип батареи (код)", 13, 14, "");
            AddSlice(result, response, "Ток заряда от сети, исходное поле", 7, 10, "А");
            AddSlice(result, response, "Напряжение основного заряда", 53, 58, "В");
            AddSlice(result, response, "Напряжение поддерживающего заряда", 59, 64, "В");
            AddSlice(result, response, "Порог отключения батареи", 65, 70, "В");
        }
        if (command == "HEEP2")
        {
            AddSlice(result, response, "Параллельный режим (код)", 1, 2, "");
            AddSlice(result, response, "Напряжение отключения в параллельном режиме", 3, 8, "В");
            AddSlice(result, response, "SOC отключения в параллельном режиме", 9, 12, "%");
            AddSlice(result, response, "Напряжение возврата к заряду", 19, 24, "В");
            AddSlice(result, response, "Напряжение возврата к разряду", 25, 30, "В");
            AddSlice(result, response, "Выравнивание батареи (код)", 31, 32, "");
            AddSlice(result, response, "Напряжение выравнивания", 33, 38, "В");
        }
        return result;
    }
    private static void AddSlice(List<InverterField> fields, string response, string label, int start, int end, string unit)
    {
        if (response.Length < end) return;
        var value = response.Substring(start, end - start).Trim();
        double number;
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            fields.Add(new InverterField(label, number.ToString("0.###", CultureInfo.CurrentCulture) + (unit.Length == 0 ? "" : " " + unit), true));
    }
}

internal sealed class InverterPollPlan
{
    internal static readonly string[] FastCommands = { "HOP", "HBAT", "HGRID" };
    private readonly string[] slow = InverterProtocol.Commands.Where(c => !FastCommands.Contains(c)).ToArray();
    private int nextSlow;
    internal string[] Next()
    {
        var command = slow[nextSlow];
        nextSlow = (nextSlow + 1) % slow.Length;
        return FastCommands.Concat(new[] { command }).ToArray();
    }
    internal static bool Verify()
    {
        var plan = new InverterPollPlan();
        var seen = new HashSet<string>();
        for (int i = 0; i < 12; i++)
        {
            var batch = plan.Next();
            if (batch.Length != 4 || !batch.Take(3).SequenceEqual(FastCommands) || !seen.Add(batch[3])) return false;
        }
        return seen.Count == 12 && seen.All(c => InverterProtocol.Commands.Contains(c)) && plan.Next()[3] == "HPV";
    }
}

internal sealed class InverterBleClient : IDisposable
{
    private static readonly MethodInfo AsTask = typeof(System.WindowsRuntimeSystemExtensions).GetMethods().First(
        m => m.Name == "AsTask" && m.IsGenericMethod && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
    private readonly InverterConnection settings;
    private BluetoothLEDevice device;
    private GattDeviceService service;
    private GattSession session;
    private GattCharacteristic sender, receiver;
    private readonly object gate = new object();
    private readonly SemaphoreSlim queryGate = new SemaphoreSlim(1, 1);
    private TaskCompletionSource<byte[]> pending;
    private MemoryStream assembly;
    private int expected, total;
    private bool disposed;
    private bool handlerAttached;
    private bool deviceHandlerAttached;
    internal InverterBleClient(InverterConnection config) { config.Validate(); settings = config; }
    private static async Task<T> Operation<T>(object operation, CancellationToken token, string stage = "GATT")
    {
        var task = (Task<T>)AsTask.MakeGenericMethod(typeof(T)).Invoke(null, new[] { operation });
        if (await Task.WhenAny(task, Task.Delay(15000, token)).ConfigureAwait(false) != task)
        {
            // Cancel the native operation too; its result must not become an unobserved late response.
            try { operation.GetType().GetMethod("Cancel").Invoke(operation, null); } catch { }
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("RWB1 не ответил. Проверьте расстояние и отключите BLE-подключение SoT на телефоне.");
        }
        try { return await task.ConfigureAwait(false); }
        catch (Exception error)
        {
            token.ThrowIfCancellationRequested();
            InverterConnectionErrors.Log(stage, error);
            if (error is OperationCanceledException || unchecked((uint)error.HResult) == 0x800704C7)
                throw new IOException("Bluetooth-соединение с RWB1 прервалось.", error);
            throw;
        }
    }
    internal async Task Connect(CancellationToken token)
    {
        await BleDiscoveryGate.Gate.WaitAsync(token).ConfigureAwait(false);
        try{await ConnectCore(token).ConfigureAwait(false);}finally{BleDiscoveryGate.Gate.Release();}
    }
    private async Task ConnectCore(CancellationToken token)
    {
        ulong address = Convert.ToUInt64(settings.Address.Replace(":", "").Replace("-", ""), 16);
        // Discovery populates Windows' device cache without pairing or changing security settings.
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        var seen = new TaskCompletionSource<bool>();
        Windows.Foundation.TypedEventHandler<BluetoothLEAdvertisementWatcher, BluetoothLEAdvertisementReceivedEventArgs> advertisement =
            delegate(BluetoothLEAdvertisementWatcher w, BluetoothLEAdvertisementReceivedEventArgs e) { if (e.BluetoothAddress == address) seen.TrySetResult(true); };
        watcher.Received += advertisement;
        try { watcher.Start(); await Task.WhenAny(seen.Task, Task.Delay(3500, token)).ConfigureAwait(false); }
        finally { watcher.Stop(); watcher.Received -= advertisement; }
        token.ThrowIfCancellationRequested();
        device = await Operation<BluetoothLEDevice>(BluetoothLEDevice.FromBluetoothAddressAsync(address), token).ConfigureAwait(false);
        if (device == null) throw new IOException("RWB1 не найден. Включите адаптер Bluetooth и освободите соединение на телефоне.");
        device.ConnectionStatusChanged += ConnectionChanged; deviceHandlerAttached = true;
        var services = await Operation<GattDeviceServicesResult>(device.GetGattServicesForUuidAsync(
            new Guid("0000fee7-0000-1000-8000-00805f9b34fb"), BluetoothCacheMode.Cached), token, "services-cached").ConfigureAwait(false);
        if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0)
            services = await Operation<GattDeviceServicesResult>(device.GetGattServicesForUuidAsync(
                new Guid("0000fee7-0000-1000-8000-00805f9b34fb"), BluetoothCacheMode.Uncached), token, "services-discover").ConfigureAwait(false);
        if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0)
            throw new IOException("Не удалось открыть RWB1. Возможно, он подключён к SoT на телефоне.");
        service = services.Services[0];
        var opened = await Operation<GattOpenStatus>(service.OpenAsync(GattSharingMode.SharedReadAndWrite), token, "service-open").ConfigureAwait(false);
        if (opened != GattOpenStatus.Success && opened != GattOpenStatus.AlreadyOpened)
            throw new IOException("Не удалось открыть BLE-службу RWB1: " + opened + ".");
        session = service.Session;
        if (session.CanMaintainConnection) session.MaintainConnection = true;
        var chars = await Operation<GattCharacteristicsResult>(service.GetCharacteristicsAsync(BluetoothCacheMode.Cached), token, "characteristics-cached").ConfigureAwait(false);
        if (chars.Status == GattCommunicationStatus.Success && chars.Characteristics.Count == 0)
            chars = await Operation<GattCharacteristicsResult>(service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached), token, "characteristics-discover").ConfigureAwait(false);
        if (chars.Status != GattCommunicationStatus.Success)
        {
            var failure = new IOException("Не удалось открыть каналы RWB1: " + chars.Status + ".");
            InverterConnectionErrors.Log("characteristics (access=" + service.DeviceAccessInformation.CurrentStatus + ")", failure);
            throw failure;
        }
        sender = chars.Characteristics.FirstOrDefault(c => c.Uuid == new Guid("0000fed5-0000-1000-8000-00805f9b34fb"));
        receiver = chars.Characteristics.FirstOrDefault(c => c.Uuid == new Guid("0000fed6-0000-1000-8000-00805f9b34fb"));
        if (sender == null || receiver == null) throw new IOException("У этого устройства отсутствуют ожидаемые каналы чтения.");
        receiver.ValueChanged += Received; handlerAttached = true;
        var status = await Operation<GattCommunicationStatus>(receiver.WriteClientCharacteristicConfigurationDescriptorAsync(
            GattClientCharacteristicConfigurationDescriptorValue.Indicate), token).ConfigureAwait(false);
        if (status != GattCommunicationStatus.Success) throw new IOException("Не удалось подписаться на ответы RWB1.");
    }
    private void ConnectionChanged(BluetoothLEDevice source, object args)
    {
        if (source.ConnectionStatus != BluetoothConnectionStatus.Disconnected) return;
        lock (gate) { if (pending != null) pending.TrySetException(new IOException("Bluetooth-соединение с RWB1 прервалось.")); }
    }
    private void Received(GattCharacteristic characteristic, GattValueChangedEventArgs args)
    {
        try
        {
            byte[] data;
            using (var reader = DataReader.FromBuffer(args.CharacteristicValue)) { data = new byte[reader.UnconsumedBufferLength]; reader.ReadBytes(data); }
            lock (gate)
            {
                if (pending == null || pending.Task.IsCompleted) return;
                if (data.Length < 3 || data[0] == 0 || data[1] == 0 || data[2] != data.Length - 3) throw new InvalidDataException("Некорректный BLE-фрагмент.");
                if (data[0] == 1) { if (assembly != null) assembly.Dispose(); assembly = new MemoryStream(); expected = 1; total = data[1]; }
                if (assembly == null || data[0] != expected || data[1] != total) throw new InvalidDataException("Нарушен порядок BLE-фрагментов.");
                assembly.Write(data, 3, data.Length - 3); expected++;
                if (data[0] == total) { pending.TrySetResult(assembly.ToArray()); assembly.Dispose(); assembly = null; }
            }
        }
        catch (Exception e) { lock (gate) { if (pending != null) pending.TrySetException(e); } }
    }
    internal async Task<InverterSample> Query(string command, CancellationToken token)
    {
        // Validate before opening the write channel; never accept arbitrary commands from UI/input.
        var payload = InverterProtocol.Encrypt(settings, command);
        await queryGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (disposed || sender == null) throw new IOException("Соединение закрыто.");
            TaskCompletionSource<byte[]> completion;
            lock (gate) { pending = completion = new TaskCompletionSource<byte[]>(); expected = total = 0; }
            int fragmentSize = session == null ? 17 : Math.Max(17, Math.Min(230, (int)session.MaxPduSize - 6));
            foreach (var fragment in InverterProtocol.Fragments(payload, fragmentSize))
            {
                token.ThrowIfCancellationRequested();
                using (var writer = new DataWriter())
                {
                    writer.WriteBytes(fragment);
                    var status = await Operation<GattCommunicationStatus>(sender.WriteValueAsync(writer.DetachBuffer(), GattWriteOption.WriteWithResponse), token).ConfigureAwait(false);
                    if (status != GattCommunicationStatus.Success) throw new IOException("RWB1 недоступен: " + status);
                }
                await Task.Delay(30, token).ConfigureAwait(false);
            }
            if (await Task.WhenAny(completion.Task, Task.Delay(6000, token)).ConfigureAwait(false) != completion.Task)
            { token.ThrowIfCancellationRequested(); throw new TimeoutException("Нет ответа на " + command + ". Соединение будет переподключено."); }
            var response = InverterProtocol.DecodeResponse(settings, await completion.Task.ConfigureAwait(false));
            return new InverterSample { Command = command, Response = response, TimeUtc = DateTime.UtcNow };
        }
        finally { lock (gate) { pending = null; if (assembly != null) { assembly.Dispose(); assembly = null; } } queryGate.Release(); }
    }
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return; disposed = true;
            if (pending != null) pending.TrySetCanceled();
            if (assembly != null) { assembly.Dispose(); assembly = null; }
        }
        // Disposing an already disconnected WinRT object can itself throw. Do not
        // let cleanup hide the original failure or prevent the next reconnect.
        try { if (receiver != null && handlerAttached) receiver.ValueChanged -= Received; } catch (Exception e) { InverterConnectionErrors.Log("unsubscribe", e); }
        try { if (device != null && deviceHandlerAttached) device.ConnectionStatusChanged -= ConnectionChanged; } catch (Exception e) { InverterConnectionErrors.Log("device-handler", e); }
        try { if (session != null && session.CanMaintainConnection) session.MaintainConnection = false; } catch (Exception e) { InverterConnectionErrors.Log("release-connection", e); }
        try { if (service != null) service.Dispose(); } catch (Exception e) { InverterConnectionErrors.Log("service-close", e); }
        try { if (session != null) session.Dispose(); } catch (Exception e) { InverterConnectionErrors.Log("session-close", e); }
        try { if (device != null) device.Dispose(); } catch (Exception e) { InverterConnectionErrors.Log("device-close", e); }
        receiver = sender = null; service = null; session = null; device = null;
    }
}

internal sealed class InverterReadings : ListView
{
    internal bool CompactView;
    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string theme, string id);
    private readonly Font numberFont = new Font("Consolas", 10);
    private readonly ImageList rowHeight = new ImageList { ImageSize = new Size(1, 30) };
    internal InverterReadings()
    {
        DoubleBuffered = true;
        View = View.Details; FullRowSelect = true; HideSelection = false; ShowItemToolTips = true;
        BorderStyle = BorderStyle.None; GridLines = false; OwnerDraw = true;
        BackColor = Theme.Surface; ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 10);
        HeaderStyle = ColumnHeaderStyle.None;
        SmallImageList = rowHeight;
        Columns.Add("Параметр", 350); Columns.Add("Значение", 190); Columns.Add("Источник", 120); Columns.Add("Команда", 75); Columns.Add("Получено", 90);
        DrawColumnHeader += delegate(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (var fill = new SolidBrush(Theme.Raised)) e.Graphics.FillRectangle(fill, e.Bounds);
            var rect = Rectangle.Inflate(e.Bounds, -10, 0);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Font, rect, Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        DrawItem += delegate(object sender, DrawListViewItemEventArgs e) { };
        DrawSubItem += delegate(object sender, DrawListViewSubItemEventArgs e)
        {
            var background = e.Item.Selected ? Theme.Raised : Theme.Surface;
            using (var fill = new SolidBrush(background)) e.Graphics.FillRectangle(fill, e.Bounds);
            var rect = Rectangle.Inflate(e.Bounds, -10, 0);
            var color = e.ColumnIndex == 1 ? Theme.Accent : e.ColumnIndex >= 2 ? Theme.Muted : Theme.Text;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, e.ColumnIndex == 1 ? numberFont : Font, rect, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        };
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetWindowTheme(Handle, "DarkMode_Explorer", null);
    }
    internal Control CreateHeader()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 32, BackColor = Theme.Raised, AccessibleName = "Параметр, значение, источник, команда, получено" };
        header.Paint += delegate(object sender, PaintEventArgs e)
        {
            int left = 0;
            foreach (ColumnHeader column in Columns)
            {
                if (column.Width == 0) continue;
                var rect = new Rectangle(left + 10, 0, Math.Max(0, column.Width - 14), header.Height);
                TextRenderer.DrawText(e.Graphics, column.Text, Font, rect, Theme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                left += column.Width;
            }
        };
        SizeChanged += delegate { if (!header.IsDisposed) header.Invalidate(); };
        return header;
    }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyColumnLayout();
    }
    internal void ApplyColumnLayout()
    {
        if (Columns.Count == 5)
        {
            Columns[0].Width = CompactView ? Math.Max(100, ClientSize.Width - 96) : Math.Max(220, ClientSize.Width - 537);
            Columns[1].Width = CompactView ? 90 : 190;
            Columns[2].Width = CompactView ? 0 : 130; Columns[3].Width = CompactView ? 0 : 95; Columns[4].Width = CompactView ? 0 : 100;
        }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { SmallImageList = null; rowHeight.Dispose(); numberFont.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class InverterCards
{
    internal readonly string[] Labels = { "Город · вход", "Из города · всего", "Выход инвертора", "Заряд батареи", "Ток батареи", "Напряжение АКБ", "Выход АКБ ≈" };
    internal readonly string[] Values = { "—", "—", "—", "—", "—", "—", "—" };
    internal static double? Read(IDictionary<string, InverterSample> samples, string command, int index)
    {
        InverterSample sample;
        if(command=="HBAT"&&JbdBleClient.Fresh(samples)){
            if(index==1)return Read(samples,"JBMS",0);if(index==2)return Read(samples,"JBMS",4);
            if(index==3)return Math.Max(0,Read(samples,"JBMS",1).Value);if(index==4)return Math.Max(0,-Read(samples,"JBMS",1).Value);
        }
        if (!samples.TryGetValue(command, out sample)) return null;
        var tokens = sample.Response.TrimStart('(').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        double value;
        return tokens.Length > index && double.TryParse(tokens[index], NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? (double?)value : null;
    }
    private static string Display(double? value, string unit)
    { return value.HasValue ? value.Value.ToString(unit=="Вт"?"0":"0.###", CultureInfo.CurrentCulture) + " " + unit : "—"; }
    internal InverterCards(IDictionary<string, InverterSample> samples)
    {
        Values[0] = Display(Read(samples, "HGRID", 0), "В");
        Values[1] = Display(Read(samples, "HGRID", 6), "Вт");
        Values[2] = Display(Read(samples, "HOP", 3), "Вт");
        Values[3] = Display(Read(samples, "HBAT", 2), "%");
        Values[5] = Display(Read(samples, "HBAT", 1), "В");
        var voltage=Read(samples,"HBAT",1);var charging=Read(samples,"HBAT",3);var discharging=Read(samples,"HBAT",4);Values[6]=Display(voltage.HasValue&&charging.HasValue&&discharging.HasValue?(double?)(voltage.Value*Math.Max(0,discharging.Value-charging.Value)):null,"Вт");
        var charge = Read(samples, "HBAT", 3);
        var discharge = Read(samples, "HBAT", 4);
        // Mains availability does not determine current direction: PV can charge the battery too.
        if (charge.HasValue && discharge.HasValue)
        {
            if (charge.Value > 0 && discharge.Value > 0)
            {
                Labels[4] = "Заряд / разряд";
                Values[4] = charge.Value.ToString("0.###") + " / " + discharge.Value.ToString("0.###") + " А";
            }
            else if (charge.Value > 0) { Labels[4] = "Ток заряда"; Values[4] = Display(charge, "А"); }
            else if (discharge.Value > 0) { Labels[4] = "Ток разряда"; Values[4] = Display(discharge, "А"); }
            else Values[4] = "0 А";
        }
    }
    internal static bool Verify()
    {
        var data = new Dictionary<string, InverterSample> {
            { "HGRID", new InverterSample { Response = "(230.0 50.0 280 170 65 40 +00860 0 06500" } },
            { "HOP", new InverterSample { Response = "(229.9 50.0 00400 00375 006" } },
            { "HBAT", new InverterSample { Response = "(04 052.7 090 009 00000" } }
        };
        var cards = new InverterCards(data);
        if (cards.Values[1] != "860 Вт" || cards.Values[2] != "375 Вт" || cards.Values[3] != "90 %" || cards.Labels[4] != "Ток заряда" || cards.Values[4] != "9 А") return false;
        data["HGRID"].Response = "(000.0 00.0 280 170 65 40 +00000";
        // Charge from solar is still charge when the utility grid is absent.
        if (new InverterCards(data).Labels[4] != "Ток заряда") return false;
        data["HBAT"].Response = "(04 052.7 090 000 00006";
        cards = new InverterCards(data);
        if (cards.Labels[4] != "Ток разряда" || cards.Values[4] != "6 А" || cards.Values[1] != "0 Вт") return false;
        data.Clear();
        return new InverterCards(data).Values.All(v => v == "—");
    }
}

internal sealed class InverterLocalView : UserControl
{
    private readonly Button connect = Dashboard.ButtonFor("Подключить");
    private readonly Button refresh = Dashboard.ButtonFor("Обновить всё");
    private readonly CheckBox automatic = new ThemeCheckBox { Text = "Автоопрос", Checked = true, AutoSize = true };
    private readonly Label status = Dashboard.LabelFor("Готов к локальному чтению по Bluetooth.", 10, Theme.Muted);
    private readonly TableLayoutPanel metricCards=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Margin=new Padding(0,8,0,8)};
    private readonly TableLayoutPanel inverterCards=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,Margin=Padding.Empty};
    private readonly TableLayoutPanel batteryCards=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,Margin=Padding.Empty};
    private readonly Control[] cardPanels=new Control[7];
    private readonly Label[] cardLabels = new Label[7], cardValues = new Label[7];
    private readonly Label[] cardAges=new Label[7];
    private readonly Label inverterAge=Dashboard.LabelFor("Ожидаю данные",9,Theme.Muted);
    private readonly Label batteryAge=Dashboard.LabelFor("Ожидаю данные",9,Theme.Muted);
    private CancellationTokenSource bmsCancel;
    private Task bmsTask;
    private string bmsFailure="";
    private string rwbFailure="";
    private readonly Label rwbBadge=new Label {AutoSize=false,Width=195,Height=26,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Muted,Margin=new Padding(8,6,0,0)};
    private readonly Label jbdBadge=new Label {AutoSize=false,Width=195,Height=26,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.Muted,Margin=new Padding(8,6,0,0)};
    private readonly Label bmsStatus=Dashboard.LabelFor("Батарея: ожидаю JBD",9,Theme.Muted);
    private readonly ConnectionDiagnostics diagnostics=new ConnectionDiagnostics();
    internal event Action<string,DateTime> SampleReceived;
    private readonly System.Windows.Forms.Timer ageClock=new System.Windows.Forms.Timer {Interval=1000};
    private readonly ToolTip cardHelp = new ToolTip();
    private readonly TableLayoutPanel detailPanel = new RoundedSidebar { Dock = DockStyle.Fill, Visible = false,
        ColumnCount = 1, RowCount = 2, Padding = new Padding(12), Margin = new Padding(0, 4, 0, 0), BackColor = Theme.Surface };
    private readonly FlowLayoutPanel categories = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
        WrapContents = true, Margin = new Padding(0, 0, 0, 9) };
    private readonly Panel detailHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly ThemeButton more = (ThemeButton)Dashboard.ButtonFor("Подробно");
    private readonly Dictionary<string, ThemeButton> categoryButtons = new Dictionary<string, ThemeButton>();
    private readonly Dictionary<string, ListView> tables = new Dictionary<string, ListView>();
    private readonly Dictionary<string, Control> detailPages = new Dictionary<string, Control>();
    private readonly Dictionary<string, ListViewItem> rows = new Dictionary<string, ListViewItem>();
    private readonly Dictionary<string, InverterSample> samples = new Dictionary<string, InverterSample>();
    private InverterConnection settings;
    private CancellationTokenSource cancellation;
    private Task running;
    private bool oneCycle, closing;
    private readonly FullRefreshRequest fullRefresh=new FullRefreshRequest();
    private volatile bool autoPolling = true;
    private readonly Label help;
    private TableLayoutPanel viewRoot;
    private Control viewHeading, connectionSettings, exportButton;
    internal Action<IWin32Window> EditWidgetSettings;
    private SettingsWindow settingsWindow;
    private readonly Button extras=Dashboard.ButtonFor("Ещё");
    private bool compactView;



    private InverterBalance balanceWindow;
    private readonly Button balanceButton=Dashboard.ButtonFor("Баланс");
    internal event Action<string> AutonomyUpdated;
    internal event Action<string> ChargeTimeUpdated;
    private bool restartPolling;
    private bool featureInverterEnabled=AppFeatures.Current.Inverter;
    private readonly InverterNotifications notifications = new InverterNotifications();
    private readonly Button notificationsButton = Dashboard.ButtonFor("Уведомления");
    private readonly AutonomySettings autonomy = AutonomySettings.Load();
    private readonly ForecastPanel forecastPanel=new ForecastPanel("Автономность");
    private readonly ForecastPanel chargeForecastPanel=new ForecastPanel("До полного заряда");
    private readonly Button forecastSettings=Dashboard.ButtonFor("Батарея…");
    private readonly System.Windows.Forms.Timer forecastClock = new System.Windows.Forms.Timer { Interval = 5000 };
    private readonly ComboBox compactCategory = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, Visible = false };
    internal InverterLocalView()
    {
        Dock = DockStyle.Fill; BackColor = Theme.Background; ForeColor = Theme.Text;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 1, RowCount = 6, Padding = new Padding(14, 10, 12, 10) };
        viewRoot = root;
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); Controls.Add(root);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = Padding.Empty };
        var heading = Dashboard.LabelFor("InvLoc", 18, Theme.Accent); heading.Margin = new Padding(0, 9, 18, 7);
        var config = Dashboard.ButtonFor("Подключение"); var export = Dashboard.ButtonFor("Экспорт");
        viewHeading = heading; connectionSettings = config; exportButton = export;
        automatic.Margin = new Padding(12, 12, 10, 4);
        toolbar.Controls.AddRange(new Control[] { heading, connect, automatic, refresh, rwbBadge, jbdBadge }); root.Controls.Add(toolbar, 0, 0);
        status.AutoSize = true; status.MaximumSize = new Size(1200, 0); status.Margin = new Padding(1, 8, 1, 6); root.Controls.Add(status, 0, 1);
        metricCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var inverterHeading=Dashboard.LabelFor("Инвертор",10,Theme.Text);inverterHeading.Margin=new Padding(0,0,0,8);
        var batteryHeading=Dashboard.LabelFor("Батарея",10,Theme.Text);batteryHeading.Margin=new Padding(0,8,0,8);
        var inverterHeader=new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Top,WrapContents=true,Margin=Padding.Empty};inverterHeader.Controls.Add(inverterHeading);inverterAge.Margin=new Padding(12,0,0,8);inverterHeader.Controls.Add(inverterAge);
        var batteryHeader=new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Top,WrapContents=true,Margin=Padding.Empty};batteryHeader.Controls.Add(batteryHeading);batteryAge.Margin=new Padding(12,8,0,8);batteryHeader.Controls.Add(batteryAge);
        metricCards.Controls.Add(inverterHeader,0,0);metricCards.Controls.Add(inverterCards,0,1);
        metricCards.Controls.Add(batteryHeader,0,2);metricCards.Controls.Add(batteryCards,0,3);
        var initial = new InverterCards(samples);
        for (int i = 0; i < 7; i++)
        {
            var card = Dashboard.Metric(initial.Labels[i], initial.Values[i]);
            cardLabels[i] = (Label)card.Controls[0]; cardValues[i] = (Label)card.Controls[1];
            card.Height=68;cardAges[i]=Dashboard.LabelFor("нет данных",8,Theme.Muted);cardAges[i].Visible=false;card.Controls.Add(cardAges[i]);
            cardLabels[i].AutoSize = false; cardLabels[i].AutoEllipsis = true; cardLabels[i].Size = new Size(110, 17);
            cardPanels[i]=card;card.Dock=DockStyle.Fill;

            (i<3?inverterCards:batteryCards).Controls.Add(card);
        }
        LayoutCardGroups(800);root.Controls.Add(metricCards, 0, 2);
        var forecasts=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,Margin=new Padding(0,4,0,0)};
        forecasts.Controls.Add(forecastPanel);forecasts.Controls.Add(chargeForecastPanel);forecasts.Controls.Add(forecastSettings);
        forecastSettings.AccessibleName="Настроить батарею и прогнозы";forecastSettings.Click+=delegate {ShowSettings("Батарея");};
        root.Controls.Add(forecasts,0,3);
        forecastClock.Tick += delegate { UpdateForecast(); }; forecastClock.Start();
        help = Dashboard.LabelFor("Bluetooth · только чтение", 9, Theme.Muted);
        help.Margin = new Padding(12, 10, 0, 7); help.MaximumSize = new Size(1200, 0);
        var detailActions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 0, 0, 8) };
        more.AccessibleName = "Показать подробную информацию";
        more.Click += delegate
        {
            detailPanel.Visible = !detailPanel.Visible;
            more.SetPrimary(detailPanel.Visible);
            more.AccessibleName = detailPanel.Visible ? "Скрыть подробную информацию" : "Показать подробную информацию";
            metricCards.Visible = !compactView || !detailPanel.Visible;
        };
        detailActions.Controls.Add(more);detailActions.Controls.Add(balanceButton);detailActions.Controls.Add(help);detailActions.Controls.Add(bmsStatus); root.Controls.Add(detailActions, 0, 4);
        balanceButton.Click+=delegate {
            if(!AppFeatures.Current.Balance)return;
            if(balanceWindow!=null && !balanceWindow.IsDisposed){balanceWindow.Activate();return;}
            balanceWindow=new InverterBalance();balanceWindow.UpdateSamples(samples);
            balanceWindow.FormClosed+=delegate {balanceWindow=null;};
            Dashboard.ShowToolWindow(balanceWindow,FindForm());
        };
        notificationsButton.Click += delegate { notifications.ShowSettings(FindForm()); };
        var featuresButton=Dashboard.ButtonFor("Функции");
        var diagnosisButton=Dashboard.ButtonFor("Диагностика связи");detailActions.Controls.Add(diagnosisButton);detailActions.Controls.Add(export);detailActions.SetFlowBreak(export,true);detailActions.Controls.Add(bmsStatus);diagnosisButton.Click+=delegate {diagnostics.Show(FindForm());};
        featuresButton.Click+=delegate {AppFeatures.Edit(FindForm());};

        var extraMenu=new ContextMenuStrip {BackColor=Theme.Surface,ForeColor=Theme.Text};
        extraMenu.Items.Add("Подробно",null,delegate {more.PerformClick();});
        var graphItem=extraMenu.Items.Add("История удалена",null,delegate {});
        var balanceItem=extraMenu.Items.Add("Баланс",null,delegate {balanceButton.PerformClick();});
        extraMenu.Items.Add(new ToolStripSeparator());
        
        extraMenu.Items.Add("Подключение",null,delegate {ShowSettings("Подключения");});
        extraMenu.Items.Add("Диагностика связи",null,delegate {diagnostics.Show(FindForm());});
        extraMenu.Items.Add("Обновить всё",null,delegate {Start(true);});
        extraMenu.Items.Add("Экспорт",null,delegate {Export();});
        extraMenu.Opening+=delegate {graphItem.Visible=false;balanceItem.Enabled=AppFeatures.Current.Balance;};
        extras.Click+=delegate {extraMenu.Show(extras,new Point(0,extras.Height));};
        Disposed+=delegate {extraMenu.Dispose();if(settingsWindow!=null)settingsWindow.Dispose();more.Dispose();notificationsButton.Dispose();balanceButton.Dispose();featuresButton.Dispose();diagnosisButton.Dispose();config.Dispose();export.Dispose();refresh.Dispose();};
        detailPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        detailPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        detailPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        detailPanel.Controls.Add(categories, 0, 0); detailPanel.Controls.Add(detailHost, 0, 1);
        root.Controls.Add(detailPanel, 0, 5);
        root.SizeChanged += delegate
        {
            var width = Math.Max(180, root.ClientSize.Width - root.Padding.Horizontal - 12);
            status.MaximumSize = help.MaximumSize = new Size(width, 0);
            metricCards.MaximumSize = new Size(Math.Min(width, 720), 0);LayoutCardGroups(width);
        };
        foreach (var name in new[] { "Обзор", "Выход и сеть", "Батарея и BMS", "Солнечные панели", "Температуры", "Прочитанные настройки", "Устройство", "Исходные ответы" })
        {
            var category = name;
            var button = (ThemeButton)Dashboard.ButtonFor(name);
            button.Margin = new Padding(0, 0, 6, 6);
            button.Click += delegate { ShowCategory(category); };
            categories.Controls.Add(button); categoryButtons.Add(name, button);
            var table = new InverterReadings { Dock = DockStyle.Fill };
            table.DoubleClick += delegate { if (table.SelectedItems.Count > 0) MessageBox.Show(this,
                string.Join(Environment.NewLine, table.SelectedItems[0].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text)), "Параметр инвертора"); };
            var page = new Panel { Dock = DockStyle.Fill, Visible = false, BackColor = Theme.Surface };
            page.Controls.Add(table); page.Controls.Add(table.CreateHeader());
            detailHost.Controls.Add(page); detailPages.Add(name, page); tables.Add(name, table);
        }
        compactCategory.Items.AddRange(categoryButtons.Keys.Cast<object>().ToArray());
        compactCategory.SelectedIndex = 0;
        compactCategory.SelectedIndexChanged += delegate { ShowCategory((string)compactCategory.SelectedItem); };
        categories.Controls.Add(compactCategory);
        compactCategory.BackColor = Theme.Raised; compactCategory.ForeColor = Theme.Text;
        ShowCategory("Обзор");
        try { settings = InverterConnection.Load(); }
        catch { status.Text = "Не удалось прочитать сохранённый ключ. Откройте «Подключение»."; }
        refresh.Enabled = settings != null;
        connect.Click += delegate { if (running != null && !running.IsCompleted) Stop(); else Start(false); };
        refresh.Click += delegate { Start(true); };
        automatic.CheckedChanged += delegate { autoPolling = automatic.Checked; if (!autoPolling) notifications.SetMonitoring(false); else { notifications.SetMonitoring(AppFeatures.Current.Inverter); EnsurePolling(); } };
        config.Click += delegate { Configure(); };
        export.Click += delegate { Export(); };
        VisibleChanged += delegate { if (Visible && settings != null && running == null) Start(false); };
        AppFeatures.Changed+=ApplyFeatures;ApplyFeatures();
        ageClock.Tick+=delegate {UpdateAges();};VisibleChanged+=delegate {ageClock.Enabled=Visible;};ageClock.Enabled=Visible;
        Disposed += delegate { ageClock.Dispose();diagnostics.Close();AppFeatures.Changed-=ApplyFeatures;closing = true; if(bmsCancel!=null)bmsCancel.Cancel(); Stop(); notifications.Dispose(); forecastClock.Dispose(); cardHelp.Dispose();if(balanceWindow!=null)balanceWindow.Dispose(); };
    }
    private void LayoutCardGroups(int width)
    {
        var groups=new[]{inverterCards,batteryCards};
        for(int g=0;g<groups.Length;g++){
            var group=groups[g];int count=g==0?3:4,columns=width>=560?count:width>=260?2:1;
            group.MaximumSize=new Size(Math.Min(width,columns*180),0);
            if(group.ColumnCount==columns&&group.RowCount==(count+columns-1)/columns)continue;
            group.SuspendLayout();
            try{
                group.ColumnCount=columns;group.RowCount=(count+columns-1)/columns;
                group.ColumnStyles.Clear();group.RowStyles.Clear();
                for(int c=0;c<columns;c++)group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/columns));
                for(int r=0;r<group.RowCount;r++)group.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                for(int i=0;i<count;i++){var card=cardPanels[(g==0?0:3)+i];if(card==null)continue;group.SetCellPosition(card,new TableLayoutPanelCellPosition(i%columns,i/columns));}
            }finally{group.ResumeLayout(true);}
        }
    }
    internal event Action<InverterCards, DateTime> CardsUpdated;
    internal void SetCompact(bool compact)
    {
        if (compactView == compact) return;
        compactView = compact;
        viewRoot.SuspendLayout();
        try
        {
            viewRoot.Padding = compact ? new Padding(6) : new Padding(14, 10, 12, 10);
            viewHeading.Visible = !compact;
            help.Visible = !compact;
            notificationsButton.Visible = !compact && AppFeatures.Current.Notifications;
            automatic.Margin = compact ? new Padding(6, 10, 0, 0) : new Padding(12, 12, 10, 4);
            metricCards.Visible = !compact || !detailPanel.Visible;
            detailPanel.MinimumSize = compact ? new Size(0, 190) : Size.Empty;
            foreach (var button in categoryButtons.Values) button.Visible = !compact;
            compactCategory.Visible = compact;
            foreach (var table in tables.Values)
            {
                var inverterTable = (InverterReadings)table;
                inverterTable.CompactView = compact;
                inverterTable.ApplyColumnLayout();
            }
            for (int i = 0; i < 7; i++)
            {
                cardPanels[i].Size = compact ? new Size(124, 56) : new Size(126, 68);
                var oldLabelFont = cardLabels[i].Font; var oldValueFont = cardValues[i].Font;
                cardLabels[i].Font = new Font("Segoe UI", compact ? 8 : 9);
                cardValues[i].Font = new Font("Consolas", compact ? 11 : 13, FontStyle.Bold);
                oldLabelFont.Dispose(); oldValueFont.Dispose();
            }
        }
        finally { viewRoot.ResumeLayout(true); }
    }
    private void StartBms()
    {
        LiveSourceCheck.State("Start requested: enabled="+AppFeatures.Current.Bms+" handle="+IsHandleCreated);
        if(closing||!AppFeatures.Current.Bms||!IsHandleCreated)return;
        if(string.IsNullOrEmpty(JbdBleClient.Address)){bmsStatus.Text="JBD: укажите JbdAddress в data/hardware.json";return;}
        if(bmsTask!=null&&!bmsTask.IsCompleted)return;
        bmsCancel=new CancellationTokenSource();var generation=bmsCancel;var token=generation.Token;
        bmsTask=Task.Run(async ()=>{
            try {
                while(!token.IsCancellationRequested){
                    bool failed=false;
                    try {
                        Ui(()=>bmsStatus.Text="Батарея: подключение к JBD…");
                        using(var client=new JbdBleClient()){
                            await client.Connect(token);LiveSourceCheck.State("JBD connected");diagnostics.JbdState("Подключено");
                            while(!token.IsCancellationRequested){var sample=await client.Read(token);LiveSourceCheck.Sample(sample);Ui(()=>UpdateSample(sample));await Task.Delay(4000,token);}
                        }
                    }catch(OperationCanceledException){throw;}
                    catch(Exception error){failed=true;LiveSourceCheck.State(error.ToString());InverterConnectionErrors.Log("jbd-read",error);Ui(()=>{bmsFailure=error.Message;diagnostics.JbdError(error.Message);bmsStatus.Text="JBD недоступна · резерв RWB1 · "+error.Message;});}
                    if(failed)await Task.Delay(15000,token);
                }
            }catch(OperationCanceledException){}
            finally {Ui(()=>{if(!object.ReferenceEquals(bmsCancel,generation))return;bmsTask=null;bmsCancel=null;generation.Dispose();if(!closing&&AppFeatures.Current.Bms)StartBms();});}
        });
    }
    internal void EnsurePolling() { var initializedHandle=Handle; StartBms(); if (settings != null) { var handle = Handle; Start(false); } if(Environment.GetCommandLineArgs().Contains("--diagnostics-preview"))diagnostics.Show(FindForm()); if (Environment.GetCommandLineArgs().Contains("--notification-preview")) notifications.Preview(); }
    private void UpdateRefreshButton()
    {
        refresh.Enabled=AppFeatures.Current.Inverter&&settings!=null&&!fullRefresh.Pending&&(cancellation==null||!cancellation.IsCancellationRequested);
        refresh.Text=fullRefresh.State==1?"Ожидает цикла…":fullRefresh.State==2?"Обновляю всё…":"Обновить всё";
        refresh.AccessibleDescription=fullRefresh.State==1?"Полный опрос поставлен в очередь после текущего цикла":fullRefresh.State==2?"Выполняется полный опрос инвертора":"Полный опрос только инвертора через RWB1; опрос JBD не прерывается";
    }
    private void Start(bool once)
    {
        if(!AppFeatures.Current.Inverter)return;
        if (running != null && !running.IsCompleted) { if(once && cancellation!=null&&!cancellation.IsCancellationRequested){fullRefresh.Queue();UpdateRefreshButton();}else if(!once)restartPolling=true; return; }
        if (settings == null) { Configure(); if (settings == null) return; }
        restartPolling=false; oneCycle = once; cancellation = new CancellationTokenSource();
        notifications.SetMonitoring(!once && autoPolling);
        connect.Text = "Отключить"; if(once)fullRefresh.Queue();UpdateRefreshButton();
        var config = settings; var token = cancellation.Token;
        running = Task.Run(async () =>
        {
            var plan = new InverterPollPlan();
            try
            {
                do
                {
                    bool retry = false;
                    try
                    {
                        Ui(() => SetStatus("Поиск RWB1… Если он занят, отключите BLE в SoT на телефоне.", false));
                        using (var client = new InverterBleClient(config))
                        {
                            diagnostics.State("Подключение…");await client.Connect(token);diagnostics.Connected();
                            do
                            {
                                var cycleStarted = DateTime.UtcNow;
                                bool fullCycle = fullRefresh.Begin(oneCycle || !autoPolling);
                                Ui(UpdateRefreshButton);
                                var commands = fullCycle ? InverterProtocol.Commands : plan.Next();
                                int count = 0;
                                foreach (var command in commands)
                                {
                                    token.ThrowIfCancellationRequested();
                                    int current = count + 1;
                                    Ui(() => SetStatus((fullCycle ? "Полное обновление" : current <= 3 ? "Обновляю карточки" : "Обновляю подробности") + " · " + current + "/" + commands.Length + " · Bluetooth", false));
                                    diagnostics.Request(command);var queryClock=System.Diagnostics.Stopwatch.StartNew();
                                    var sample = await client.Query(command, token);LiveSourceCheck.Sample(sample);
                                    queryClock.Stop();diagnostics.Reply(sample,queryClock.Elapsed.TotalMilliseconds);
                                    
                                    count++; Ui(() => UpdateSample(sample));
                                    await Task.Delay(1000, token);
                                }
                                if(fullCycle){fullRefresh.Complete();Ui(UpdateRefreshButton);}
                                var duration = (DateTime.UtcNow - cycleStarted).TotalSeconds;
                                Ui(() => { help.Text = fullCycle ? "Bluetooth · полный цикл " + duration.ToString("0") + " с" : "Карточки · каждые ~" + duration.ToString("0") + " с · подробности по очереди";
                                    SetStatus((fullCycle ? "Полный цикл получен" : "Основные показания обновлены") + " · " + DateTime.Now.ToString("HH:mm:ss") + " · Bluetooth", false); });
                            } while (!oneCycle && (autoPolling || fullRefresh.Pending) && !token.IsCancellationRequested);
                        }
                        break;
                    }
                    catch (Exception error)
                    {
                        token.ThrowIfCancellationRequested();
                        fullRefresh.Retry();Ui(UpdateRefreshButton);
                        diagnostics.Error(error);
                        InverterConnectionErrors.Log("poll-reconnect", error);
                        Ui(() => ShowConnectionProblem(error, !oneCycle && autoPolling));
                        if (oneCycle || !autoPolling) break;
                        retry = true;
                    }
                    if (retry) await Task.Delay(15000, token);
                } while (!token.IsCancellationRequested);
            }
            catch (OperationCanceledException) { Ui(() => SetStatus("Отключено. На экране — последние полученные значения.", false)); }
            catch (Exception error) { Ui(() => ShowConnectionProblem(error, false)); }
            finally { Ui(() => { running=null; fullRefresh.Cancel(); if(cancellation!=null){cancellation.Dispose();cancellation=null;} notifications.SetMonitoring(false); connect.Text = "Подключить"; connect.Enabled = AppFeatures.Current.Inverter; UpdateRefreshButton(); if(restartPolling && !closing && AppFeatures.Current.Inverter && autoPolling)Start(false); }); }
        });
    }
    private void Stop()
    {
        restartPolling=false;fullRefresh.Cancel();
        diagnostics.State("Опрос остановлен пользователем / настройками");
        notifications.SetMonitoring(false);
        if (cancellation != null) cancellation.Cancel();
        UpdateRefreshButton();
        if (!closing && !IsDisposed && running != null && !running.IsCompleted) { connect.Text = "Отключаю…"; connect.Enabled = false; }
    }
    private void ShowCategory(string category)
    {
        foreach (var item in detailPages) item.Value.Visible = item.Key == category;
        foreach (var item in categoryButtons) item.Value.SetPrimary(item.Key == category);
        detailPages[category].BringToFront();
    }
    private void Ui(Action action)
    {
        if (closing || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke((Action)(() => { if (!closing && !IsDisposed) action(); })); } catch (InvalidOperationException) { }
    }
    private void SetStatus(string text, bool error) { status.Text = text; status.ForeColor = error ? Color.FromArgb(255, 184, 133) : Theme.Muted; }
    private void ShowConnectionProblem(Exception error, bool retry)
    {
        rwbFailure=InverterConnectionErrors.Describe(error);
        var last = samples.Count == 0 ? "Показания ещё не получены." : "Последние данные — " + samples.Values.Max(s => s.TimeUtc).ToLocalTime().ToString("HH:mm:ss") + ".";
        SetStatus("RWB1: "+(retry?"нет ответа · повтор через 15 с":"опрос завершён с ошибкой")+". "+last, true);
        help.Text = retry?"RWB1: ожидаю повтор подключения":"RWB1: опрос остановлен";
        UpdateAges();
    }
    private void UpdateSample(InverterSample sample)
    {
        if(sample.Command=="JBMS"&&!AppFeatures.Current.Bms)return;

        samples[sample.Command] = sample;
        if(sample.Command!="JBMS")rwbFailure="";
        if(SampleReceived!=null){
            if(sample.Command=="JBMS"){SampleReceived("JBMS",sample.TimeUtc);SampleReceived("HBAT",sample.TimeUtc);}
            else if(sample.Command!="HBAT"||!JbdBleClient.Fresh(samples))SampleReceived(sample.Command,sample.TimeUtc);
        }
        if(sample.Command=="JBMS"){diagnostics.JbdReply(sample.TimeUtc);bmsFailure="";bmsStatus.Text="Батарея: JBD напрямую · "+InverterCards.Read(samples,"JBMS",2).Value.ToString("0.00")+" / "+InverterCards.Read(samples,"JBMS",3).Value.ToString("0.00")+" А·ч";}
        if(sample.Command=="JBMS"){
            var v=InverterCards.Read(samples,"HBAT",1).Value;var soc=InverterCards.Read(samples,"HBAT",2).Value;var c=InverterCards.Read(samples,"HBAT",3).Value;var d=InverterCards.Read(samples,"HBAT",4).Value;
            notifications.Observe(new InverterSample {Command="HBAT",TimeUtc=sample.TimeUtc,Response=string.Join(" ",new[]{0.0,v,soc,c,d}.Select(x=>x.ToString(CultureInfo.InvariantCulture)))},autonomy.ReservePct);
        }else if(sample.Command!="HBAT"||!JbdBleClient.Fresh(samples))notifications.Observe(sample, autonomy.ReservePct);
        UpdateForecast();
        foreach(var table in tables.Values)table.BeginUpdate();
        try {
        var fields = sample.Command=="JBMS" ? new List<InverterField> {
            new InverterField("JBD · напряжение",InverterCards.Read(samples,"JBMS",0)+" В",true),
            new InverterField("JBD · ток (+ заряд / − разряд)",InverterCards.Read(samples,"JBMS",1)+" А",true),
            new InverterField("JBD · остаточная ёмкость",InverterCards.Read(samples,"JBMS",2)+" А·ч",true),
            new InverterField("JBD · полная ёмкость",InverterCards.Read(samples,"JBMS",3)+" А·ч",true),
            new InverterField("JBD · заряд",InverterCards.Read(samples,"JBMS",4)+" %",true),
            new InverterField("JBD · циклы",InverterCards.Read(samples,"JBMS",5).Value.ToString("0"),true)
        } : InverterProtocol.Fields(sample.Command, sample.Response);
        int index = 0;
        foreach (var field in fields)
        {
            PutRow(InverterProtocol.Category(sample.Command), sample.Command + ":" + index, field.Name, field.Value, sample, field.Known);
            if (field.Known && sample.Command != "HEEP1" && sample.Command != "HEEP2") PutRow("Обзор", sample.Command + ":" + index, field.Name, field.Value, sample, field.Known);
            index++;
        }
        PutRow("Исходные ответы", sample.Command, sample.Command + " · полный ответ", sample.Response, sample);
        } finally {foreach(var table in tables.Values)table.EndUpdate();}
        var cards = new InverterCards(samples);
        if (CardsUpdated != null) CardsUpdated(cards, sample.TimeUtc);
        var batterySource=JbdBleClient.Fresh(samples)?"JBMS":"HBAT";
        var commands = new[] { "HGRID", "HGRID", "HOP", batterySource, batterySource, batterySource, batterySource };
        var descriptions = new[] { "Напряжение на входе инвертора от города", "Мощность на входе от города, включая заряд батареи; не суммируется с выходом",
            "Активная мощность нагрузки на выходе инвертора", "Заряд батареи", "Направление и величина тока по ответу инвертора", "Напряжение батареи", "Мощность разряда ≈ напряжение × чистый ток. JBD: ток с шагом 0,01 А; RWB1: целые А. При заряде выход 0 Вт" };
        for (int i = 0; i < 7; i++)
        {
            cardLabels[i].Text = cards.Labels[i]; cardValues[i].Text = cards.Values[i];
            InverterSample source;
            var tooltip = (i>=3?(JbdBleClient.Fresh(samples)?"JBD напрямую · ":"RWB1 · "):"") + descriptions[i] + (samples.TryGetValue(commands[i], out source) ? " · получено " + source.TimeUtc.ToLocalTime().ToString("HH:mm:ss") : " · ожидаю данные");
            cardValues[i].ForeColor = source != null && DateTime.UtcNow - source.TimeUtc < TimeSpan.FromSeconds(60) ? Theme.Text : Theme.Muted;
            cardHelp.SetToolTip(cardLabels[i], tooltip); cardHelp.SetToolTip(cardValues[i], tooltip);
        }
        UpdateAges();
    }
    private static string BadgeText(string name,bool enabled,bool polling,bool failed,DateTime last,double freshSeconds)
    {
        string state=!enabled?"выключен":!polling?"опрос остановлен":failed?"повтор подключения":last==default(DateTime)?"ожидаю ответ":DateTime.UtcNow-last>TimeSpan.FromSeconds(freshSeconds)?"нет свежих данных":"подключён";
        return name+" · "+state+(last==default(DateTime)?"":" · "+DataAge.Format(last));
    }
    private void UpdateConnectionBadges()
    {
        var rwbSample=samples.Values.Where(sample=>sample.Command!="JBMS").OrderByDescending(sample=>sample.TimeUtc).FirstOrDefault();
        InverterSample jbdSample;samples.TryGetValue("JBMS",out jbdSample);
        var rwbAt=rwbSample==null?default(DateTime):rwbSample.TimeUtc;var jbdAt=jbdSample==null?default(DateTime):jbdSample.TimeUtc;
        var rwbText=BadgeText("RWB1",AppFeatures.Current.Inverter,running!=null&&!running.IsCompleted,rwbFailure.Length>0,rwbAt,30);
        var jbdText=BadgeText("JBD",AppFeatures.Current.Bms,bmsTask!=null&&!bmsTask.IsCompleted,bmsFailure.Length>0,jbdAt,15);
        if(rwbBadge.Text!=rwbText)rwbBadge.Text=rwbText;
        if(jbdBadge.Text!=jbdText)jbdBadge.Text=jbdText;
        rwbBadge.ForeColor=rwbText.Contains("подключён")?Theme.Accent:rwbFailure.Length>0?Color.FromArgb(255,184,133):Theme.Muted;
        jbdBadge.ForeColor=jbdText.Contains("подключён")?Theme.Accent:bmsFailure.Length>0?Color.FromArgb(255,184,133):Theme.Muted;
        rwbBadge.AccessibleName=rwbText;jbdBadge.AccessibleName=jbdText;
        var rwbDescription=rwbFailure.Length>0?rwbFailure:rwbAt==default(DateTime)?"Ответ RWB1 ещё не получен":"Последний ответ RWB1: "+rwbAt.ToLocalTime().ToString("HH:mm:ss");
        var jbdDescription=bmsFailure.Length>0?bmsFailure:jbdAt==default(DateTime)?"Ответ JBD ещё не получен":"Последний ответ JBD: "+jbdAt.ToLocalTime().ToString("HH:mm:ss");
        if(rwbBadge.AccessibleDescription!=rwbDescription){rwbBadge.AccessibleDescription=rwbDescription;cardHelp.SetToolTip(rwbBadge,rwbDescription);}
        if(jbdBadge.AccessibleDescription!=jbdDescription){jbdBadge.AccessibleDescription=jbdDescription;cardHelp.SetToolTip(jbdBadge,jbdDescription);}
    }
    private static string GroupAge(DateTime[] times,DateTime now)
    {
        var present=times.Where(at=>at!=default(DateTime)).ToArray();
        if(present.Length==0)return "ожидаю данные";
        var oldest=present.Min();bool stale=now-oldest>TimeSpan.FromSeconds(30);
        string prefix=present.Length<times.Length?"часть данных отсутствует · ":stale?"данные устарели · ":"";
        return prefix+"возраст до "+DataAge.Format(oldest);
    }
    private void UpdateAges()
    {
        UpdateConnectionBadges();
        var currentCards=new InverterCards(samples);
        for(int i=0;i<7;i++){cardLabels[i].Text=currentCards.Labels[i];cardValues[i].Text=currentCards.Values[i];}
        if(CardsUpdated!=null)CardsUpdated(currentCards,DateTime.UtcNow);
        InverterSample selectedBattery;
        if(samples.TryGetValue(JbdBleClient.Fresh(samples)?"JBMS":"HBAT",out selectedBattery)&&SampleReceived!=null)SampleReceived("HBAT",selectedBattery.TimeUtc);
        var batterySource=JbdBleClient.Fresh(samples)?"JBMS":"HBAT";
        var commands=new[]{"HGRID","HGRID","HOP",batterySource,batterySource,batterySource,batterySource};
        if(AppFeatures.Current.Bms&&!JbdBleClient.Fresh(samples))bmsStatus.Text="Батарея: резерв RWB1 · "+(bmsFailure.Length>0?bmsFailure:"ожидаю JBD");
        var times=commands.Select(command=>{InverterSample sample;return samples.TryGetValue(command,out sample)?sample.TimeUtc:default(DateTime);}).ToArray();
        var now=DateTime.UtcNow;
        inverterAge.Text="RWB1 · "+GroupAge(times.Take(3).ToArray(),now);
        batteryAge.Text=(batterySource=="JBMS"?"JBD":"RWB1")+" · "+GroupAge(times.Skip(3).ToArray(),now);
        inverterAge.ForeColor=times.Take(3).Any(at=>at!=default(DateTime)&&now-at>TimeSpan.FromSeconds(30))?Color.FromArgb(255,184,133):Theme.Muted;
        batteryAge.ForeColor=times.Skip(3).Any(at=>at!=default(DateTime)&&now-at>TimeSpan.FromSeconds(30))?Color.FromArgb(255,184,133):Theme.Muted;
        for(int i=0;i<7;i++)
        {
            DateTime at=times[i];
            var group= i<3?times.Take(3):times.Skip(3);
            DateTime newest=group.Max();
            cardAges[i].Visible=at==default(DateTime)?newest!=default(DateTime):(newest-at).TotalSeconds>10;
            bool stale=at==default(DateTime) || DateTime.UtcNow-at>TimeSpan.FromSeconds(30);
            if(cardAges[i].Visible)cardAges[i].Text=(stale && at!=default(DateTime)?"Устарело · ":"")+DataAge.Format(at);else if(cardAges[i].Text.Length>0)cardAges[i].Text="";
            cardAges[i].ForeColor=stale?Color.FromArgb(255,184,133):Theme.Muted;
            cardValues[i].ForeColor=stale?Theme.Muted:Theme.Text;
        }
    }
    private void UpdateForecast()
    {
        if(balanceWindow!=null && !balanceWindow.IsDisposed)balanceWindow.UpdateSamples(samples);
        if(!AppFeatures.Current.Forecast){if(AutonomyUpdated!=null)AutonomyUpdated("Автономность · выключена");if(ChargeTimeUpdated!=null)ChargeTimeUpdated("До 100% · выключено");return;}
        string explanation;
        var autonomyText=AutonomyForecast.Describe(autonomy,samples,out explanation);
        bool direct=JbdBleClient.Fresh(samples);
        string source=direct?"JBD":"RWB1 (SoT) · резерв";
        string autonomyBasis=source+" · до "+autonomy.ReservePct+"%";
        if(autonomyText.Contains("ожидаю")||autonomyText.Contains("недостаточно"))autonomyBasis="Ожидаю свежие показания";
        else if(direct&&InverterCards.Read(samples,"JBMS",1)>=0)autonomyBasis="JBD + RWB1 · по нагрузке";
        if(forecastPanel.AccessibleDescription!=explanation)cardHelp.SetToolTip(forecastPanel,explanation);forecastPanel.Present(autonomyText,autonomyBasis,explanation);
        if(AutonomyUpdated!=null)AutonomyUpdated(autonomyText);
        var chargeText=AutonomyForecast.DescribeCharge(autonomy,samples,out explanation);
        if(chargeForecastPanel.AccessibleDescription!=explanation)cardHelp.SetToolTip(chargeForecastPanel,explanation);chargeForecastPanel.Present(chargeText,chargeText.Contains("ожидаю")?"Ожидаю свежие показания":source+" · текущий ток",explanation);
        if(ChargeTimeUpdated!=null)ChargeTimeUpdated(chargeText);
    }

    private void ApplyFeatures()
    {
        var f=AppFeatures.Current;
        if(f.Bms)StartBms();else {if(bmsCancel!=null)bmsCancel.Cancel();samples.Remove("JBMS");bmsStatus.Text="Батарея: RWB1 · прямой опрос JBD выключен";diagnostics.JbdState("Опрос выключен");}
        forecastPanel.Visible=chargeForecastPanel.Visible=forecastSettings.Visible=f.Forecast;balanceButton.Visible=f.Balance;
        notificationsButton.Visible=f.Notifications && !compactView;
        forecastClock.Enabled=f.Forecast || f.Balance;
        notifications.ApplyFeatures();

        if(!f.Balance && balanceWindow!=null)balanceWindow.Close();
        if(!f.Inverter)Stop();
        connect.Enabled=automatic.Enabled=f.Inverter;UpdateRefreshButton();
        if(!featureInverterEnabled && f.Inverter)EnsurePolling();
        featureInverterEnabled=f.Inverter;UpdateForecast();
    }
    private void PutRow(string category, string id, string name, string value, InverterSample sample, bool known = false)
    {
        string key = category + ":" + id;
        ListViewItem row;
        if (!rows.TryGetValue(key, out row))
        {
            row = new ListViewItem(new[] { name, value, sample.Command=="JBMS"?"JBD · BLE":"SoT · RWB1", sample.Command, "" });
            tables[category].Items.Add(row); rows.Add(key, row);
        }
        row.SubItems[0].Text = name; row.SubItems[1].Text = value;
        row.SubItems[4].Text = sample.TimeUtc.ToLocalTime().ToString("HH:mm:ss");
        row.ToolTipText=(sample.Command=="JBMS"?"Прямое чтение JBD по Bluetooth.":"Ответ инвертора через RWB1; разбор полей SoT.")+
            (known?" Назначение поля определено.":category=="Исходные ответы"?" Исходный ответ без преобразования.":" Назначение этого поля ещё не расшифровано.")+
            " Получено "+sample.TimeUtc.ToLocalTime().ToString("dd.MM HH:mm:ss")+
            ((sample.Command=="HBMS2"||sample.Command=="HBMS3")?" Эти поля ранее оставались неизменными; свежий ответ не гарантирует актуальность значения. В прогнозе автономности они не используются.":"");
    }
    internal static int RefreshControlSelfTest()
    {
        using(var view=new InverterLocalView()){
            view.settings=new InverterConnection();
            var worker=new TaskCompletionSource<bool>();view.running=worker.Task;view.cancellation=new CancellationTokenSource();
            view.Start(true);
            if(!object.ReferenceEquals(view.running,worker.Task)||view.fullRefresh.State!=1||view.refresh.Enabled||view.refresh.Text!="Ожидает цикла…")return 10;
            view.Start(true);if(view.fullRefresh.State!=1)return 11;
            if(!view.fullRefresh.Begin(false))return 12;
            view.fullRefresh.Complete();view.UpdateRefreshButton();
            if(!view.refresh.Enabled||view.refresh.Text!="Обновить всё")return 13;
            view.Stop();if(view.fullRefresh.Pending||view.refresh.Enabled||!view.cancellation.IsCancellationRequested)return 14;
        }
        return 0;
    }
    internal static int LayoutSelfTest()
    {
        using(var view=new InverterLocalView())
        {
            for(int i=0;i<3;i++){view.SetCompact(true);view.SetCompact(false);}
            var toolbar=view.refresh.Parent;
            if(toolbar==null || toolbar.Controls.Count!=6 || view.connectionSettings.Parent!=null || view.exportButton.Parent==null)return 4;
            if(view.extras.Text!="Ещё")return 5;
            if(ForecastPanel.ValueText("Автономность ≈ 4 ч 0 мин")!="≈ 4 ч 0 мин"||ForecastPanel.ValueText("До 100% · ожидаю данные")!="Ожидаю данные")return 40;
            var testNow=DateTime.UtcNow;
            if(GroupAge(new[]{default(DateTime)},testNow)!="ожидаю данные")return 30;
            if(!GroupAge(new[]{testNow.AddMinutes(-2),testNow.AddMinutes(-2)},testNow).Contains("устарели"))return 31;
            if(!GroupAge(new[]{default(DateTime),testNow},testNow).Contains("часть данных"))return 32;
            if(!BadgeText("JBD",true,true,false,DateTime.UtcNow,15).Contains("подключён"))return 20;
            if(!BadgeText("RWB1",true,true,true,DateTime.UtcNow,30).Contains("повтор подключения"))return 21;
            if(!BadgeText("JBD",false,false,false,default(DateTime),15).Contains("выключен"))return 22;
            view.LayoutCardGroups(800);if(view.inverterCards.ColumnCount!=3||view.batteryCards.ColumnCount!=4)return 6;
            view.LayoutCardGroups(420);if(view.inverterCards.ColumnCount!=2||view.batteryCards.ColumnCount!=2)return 7;
            if(view.cardPanels[0].Parent!=view.inverterCards||view.cardPanels[6].Parent!=view.batteryCards)return 8;
        }
        return 0;
    }
    internal void ShowSettings(string section="Функции")
    {
        if(settingsWindow!=null&&!settingsWindow.IsDisposed){settingsWindow.SelectSection(section);settingsWindow.Activate();return;}
        var sections=new Dictionary<string,Action<IWin32Window>> {
            {"Виджет",owner=> {if(EditWidgetSettings!=null)EditWidgetSettings(owner);}},
            {"Уведомления",owner=>notifications.ShowSettings(owner)},
            {"Батарея",owner=>autonomy.Edit(owner,UpdateForecast)},
            {"Функции",owner=>AppFeatures.Edit(owner)},
            {"Подключения",owner=>Configure(owner)}
        };
        settingsWindow=new SettingsWindow(sections,section);settingsWindow.FormClosed+=delegate {settingsWindow=null;};
        Dashboard.ShowToolWindow(settingsWindow,FindForm());
    }
    internal static int RenderConnectionPreview(string path){using(var view=new InverterLocalView()){view.Configure(null,path);}return 0;}
    private void Configure(IWin32Window owner=null,string previewPath=null)
    {
        var dialog = new Form { Text = "Инв локал · подключение", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(560, 330), MinimumSize = new Size(576, 369), BackColor = Theme.Background, ForeColor = Theme.Text, Font = new Font("Segoe UI",10) };
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 2, RowCount = 5 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 135)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            var address = new TextBox { Dock = DockStyle.Top, Text = settings == null ? "" : settings.Address };
            var key = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true, Text = settings == null ? "" : settings.Key };
            var iv = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true, Text = settings == null ? "" : settings.IV };
            var showKeys=new ThemeCheckBox {Text="Показать ключ и IV",AutoSize=true,ForeColor=Theme.Text};showKeys.CheckedChanged+=delegate {key.UseSystemPasswordChar=iv.UseSystemPasswordChar=!showKeys.Checked;};
            var labels = new[] { "BLE-адрес", "Ключ AES (HEX)", "IV (HEX)" }; var boxes = new[] { address, key, iv };
            for (int i = 0; i < 3; i++) { layout.Controls.Add(Dashboard.LabelFor(labels[i], 10, Theme.Muted), 0, i); layout.Controls.Add(boxes[i], 1, i); }
            var note = Dashboard.LabelFor("Подключения сохраняются в папке приложения. Для изменения сначала отключите опрос. Здесь нет изменения параметров инвертора. Подключение — Bluetooth; локальный Wi-Fi API не подтверждён.", 9, Theme.Muted);
            note.Dock = DockStyle.Fill; layout.Controls.Add(note, 0, 3); layout.SetColumnSpan(note, 2);
            var save = Dashboard.ButtonFor("Сохранить");var footer=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,WrapContents=false};showKeys.Margin=new Padding(0,8,16,0);footer.Controls.Add(showKeys);footer.Controls.Add(save);layout.Controls.Add(footer,0,4);layout.SetColumnSpan(footer,2);
            save.Click += delegate
            {
                if(running!=null && !running.IsCompleted){MessageBox.Show(dialog,"Сначала отключите опрос на главном экране InvLoc.","Подключение");return;}
                try { var value = new InverterConnection { Address = address.Text.Trim(), Key = key.Text.Trim(), IV = iv.Text.Trim() }; value.Save(); settings = value; UpdateRefreshButton(); dialog.Close(); }
                catch (Exception error) { MessageBox.Show(dialog, error.Message, "Подключение"); }
            };
            dialog.Controls.Add(layout); Theme.Inputs(dialog); if(previewPath!=null){address.Text="00:00:00:00:00:00";key.Text="";iv.Text="";dialog.FormBorderStyle=FormBorderStyle.None;dialog.CreateControl();dialog.PerformLayout();Theme.RenderPreview(layout,previewPath);dialog.Dispose();return;} if(owner is SettingsWindow)Dashboard.ShowToolWindow(dialog,owner);else {using(dialog)dialog.ShowDialog(this);}
        }
    }
    private void Export()
    {
        if (samples.Count == 0) { MessageBox.Show(this, "Сначала получите показания.", "Экспорт"); return; }
        using (var dialog = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "inverter-local-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try { File.WriteAllText(dialog.FileName, new JavaScriptSerializer().Serialize(samples.Values.ToArray()), Encoding.UTF8); }
            catch (Exception error) { MessageBox.Show(this, error.Message, "Экспорт"); }
        }
    }
    internal static int SelfTest(string capturedPath)
    {
        if (!InverterCards.Verify()) return 12;
        if (!InverterPollPlan.Verify()) return 15;
        var windowsCancel = new System.Runtime.InteropServices.COMException("Операция была отменена пользователем", unchecked((int)0x800704C7));
        if (InverterConnectionErrors.Describe(windowsCancel).Contains("пользовател")) return 13;
        if (InverterConnectionErrors.Describe(new OperationCanceledException()) != "Bluetooth-соединение с RWB1 прервалось.") return 14;
        var captured = new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(capturedPath));
        var counts = new HashSet<string>();
        foreach (var row in captured)
        {
            var command = (string)row["command"]; var response = (string)row["responseText"];
            if (InverterProtocol.Commands.Contains(command)) { if (InverterProtocol.Fields(command, response).Count == 0) return 4; counts.Add(command); }
        }
        if (counts.Count != 15) return 5;
        var settings = InverterConnection.Load(); if (settings == null) return 6;
        foreach (var cmd in InverterProtocol.Commands)
        {
            var payload = InverterProtocol.Encrypt(settings, cmd);
            var fragments = InverterProtocol.Fragments(payload).ToArray();
            if (!payload.SequenceEqual(fragments.SelectMany(f => f.Skip(3)))) return 7;
            var request = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(InverterProtocol.Decrypt(settings, payload));
            if (Convert.ToInt32(request["CID"]) != 30024) return 8;
        }
        try { InverterProtocol.Encrypt(settings, "PSDV"); return 9; } catch (ArgumentException) { }
        return 0;
    }
    internal static int Probe(string path, bool stability = false, bool fast = false)
    {
        try
        {
            var result = Task.Run(async () =>
            {
                var captured = new List<InverterSample>();
                var plan = new InverterPollPlan();
                using (var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(3)))
                {
                    for (int connection = 0; connection < (stability ? 2 : 1); connection++)
                    {
                        if (connection > 0) await Task.Delay(5000, cancel.Token);
                        bool connected = false;
                        for (int attempt = 0; attempt < 3 && !connected; attempt++)
                        {
                            if (attempt > 0) await Task.Delay(15000, cancel.Token);
                            using (var client = new InverterBleClient(InverterConnection.Load()))
                            {
                                Exception failure = null;
                                try { await client.Connect(cancel.Token); connected = true; }
                                catch (Exception error) { failure = error; InverterConnectionErrors.Log("probe-connect-attempt-" + (attempt + 1), error); }
                                if (!connected) { if (attempt == 2) throw failure; continue; }
                                int cycles = fast ? 6 : stability && connection == 0 ? 2 : 1;
                                for (int cycle = 0; cycle < cycles; cycle++)
                                {
                                    var commands = fast ? plan.Next() : connection == 0 ? InverterProtocol.Commands : new[] { "HOP", "HBAT", "HGRID" };
                                    foreach (var command in commands)
                                    {
                                        captured.Add(await client.Query(command, cancel.Token));
                                        File.WriteAllText(path, new JavaScriptSerializer().Serialize(captured), Encoding.UTF8);
                                        await Task.Delay(1000, cancel.Token);
                                    }
                                }
                            }
                        }
                    }
                }
                return captured;
            }).GetAwaiter().GetResult();
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(result), Encoding.UTF8);
            return result.Count == (fast ? 24 : stability ? 33 : 15) ? 0 : 10;
        }
        catch (Exception error) { File.WriteAllText(path + ".error.txt", error.ToString()); return 11; }
    }
}

