using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web.Script.Serialization;
using Data = System.Collections.Generic.Dictionary<string, object>;

public sealed class LanProfile
{
    public string Name { get; set; }
    public string Id { get; set; }
    public string Host { get; set; }
    public string Key { get; set; }
    public string Version { get; set; }
    public int SwitchDp { get; set; }
    public bool Metering { get; set; }
    public int DeviceType { get; set; }
    public int TemperatureDp { get; set; }
    public int HumidityDp { get; set; }
    public int TemperatureScale { get; set; }
    public int HumidityScale { get; set; }

    internal static bool IsIPv4(string value)
    {
        IPAddress address;
        return IPAddress.TryParse(value, out address) && address.AddressFamily == AddressFamily.InterNetwork &&
            address.ToString() == value;
    }
}

internal sealed class TuyaLan : ITuya
{
    private readonly Dictionary<string, LanProfile> profiles;
    private readonly Dictionary<string, Data> lastRead = new Dictionary<string, Data>();

    internal TuyaLan(IEnumerable<LanProfile> devices)
    {
        profiles = devices.ToDictionary(device => device.Id);
    }

    public IEnumerable<Data> Devices()
    {
        return profiles.Values.Select(profile => new Data { { "id", profile.Id }, { "name", profile.Name } });
    }

    public Data Specification(string id)
    {
        Data values;
        var profile = profiles[id];
        if (!lastRead.TryGetValue(id, out values)) return new Data();
        var functions = new List<Data>();
        if (profile.DeviceType != 3 && TuyaCloud.Read(values, Relay(profile)) is bool)
            functions.Add(Function("switch_1", "Boolean"));
        if (IsStrip(profile))
        {
            if (Brightness(profile, values) != null) functions.Add(Function("led_brightness", "Percent"));
            if (ColorData(profile, values) != null) functions.Add(Function("led_color", "Color"));
        }
        var measurements = new[] {
            new Data { { "code", "va_temperature" }, { "values", new Data { { "scale", profile.TemperatureScale } } } },
            new Data { { "code", "va_humidity" }, { "values", new Data { { "scale", profile.HumidityScale } } } }
        };
        return new Data { { "functions", functions }, { "status", measurements } };
    }

    private static Data Function(string code, string type)
    {
        return new Data { { "code", code }, { "type", type } };
    }

    private static bool IsStrip(LanProfile profile) { return profile.DeviceType == 1 || profile.DeviceType == 2; }
    private static string Relay(LanProfile profile) { return profile.SwitchDp.ToString(CultureInfo.InvariantCulture); }
    private static string ModeDp(LanProfile profile) { return profile.DeviceType == 1 ? "21" : "2"; }
    private static string BrightnessDp(LanProfile profile) { return profile.DeviceType == 1 ? "22" : "3"; }
    private static string ColorDp(LanProfile profile) { return profile.DeviceType == 1 ? "24" : "5"; }
    private static int ColorMax(LanProfile profile) { return profile.DeviceType == 1 ? 1000 : 255; }

    private static string ColorData(LanProfile profile, Data values)
    {
        var hex = TuyaCloud.Read(values, ColorDp(profile)) as string;
        var length = profile.DeviceType == 1 ? 12 : 14;
        return hex != null && hex.Length == length && hex.All(Uri.IsHexDigit) ? hex : null;
    }

    internal LightSetting CurrentLight(string id)
    {
        var profile = profiles[id];
        if (!IsStrip(profile)) return null;
        Data values;
        if (!lastRead.TryGetValue(id, out values)) return null;
        var color = ColorData(profile, values);
        if (color == null) return null;
        int start = profile.DeviceType == 1 ? 0 : 6;
        int size = profile.DeviceType == 1 ? 4 : 2;
        var hue = Convert.ToInt32(color.Substring(start, 4), 16) % 360;
        var saturation = (int)Math.Round(100.0 * Convert.ToInt32(color.Substring(start + 4, size), 16) / ColorMax(profile));
        return new LightSetting(hue, saturation, Brightness(profile, values) ?? 100);
    }

    private static bool IsColorMode(LanProfile profile, Data values)
    {
        return TuyaCloud.Str(values, ModeDp(profile)) == "colour";
    }

    private static int? Brightness(LanProfile profile, Data values)
    {
        var color = ColorData(profile, values);
        var white = TuyaCloud.Read(values, BrightnessDp(profile));
        if (color != null && (IsColorMode(profile, values) || !(white is int)))
        {
            int size = profile.DeviceType == 1 ? 4 : 2;
            return Math.Min(100, (int)Math.Round(100.0 * Convert.ToInt32(color.Substring(color.Length - size), 16) / ColorMax(profile)));
        }
        return white is int ? Math.Max(0, Math.Min(100, (int)Math.Round(100.0 * (int)white / ColorMax(profile)))) : (int?)null;
    }

    public IEnumerable<Data> Status(string id)
    {
        var profile = profiles[id];
        if (!LanProfile.IsIPv4(profile.Host))
            throw new InvalidOperationException("Укажите локальный IP устройства в настройках «Локальная сеть».");
        var values = Invoke(Arguments(profile, "status")) as Data;
        if (values == null || values.Count == 0)
            throw new InvalidOperationException("Устройство не вернуло данные. Проверьте версию протокола и Local Key.");
        lastRead[id] = values;
        var relay = Relay(profile);
        var status = values.OrderBy(point => point.Key.PadLeft(4, '0')).Select(point =>
        {
            string code = "DP " + point.Key;
            if (profile.DeviceType == 3)
            {
                if (point.Key == profile.TemperatureDp.ToString(CultureInfo.InvariantCulture)) code = "va_temperature";
                if (point.Key == profile.HumidityDp.ToString(CultureInfo.InvariantCulture)) code = "va_humidity";
            }
            else if (point.Key == relay && point.Value is bool) code = "switch_1";
            else if (profile.DeviceType == 0 && profile.Metering)
            {
                switch (point.Key)
                {
                    case "18": code = "cur_current"; break;
                    case "19": code = "cur_power"; break;
                    case "20": code = "cur_voltage"; break;
                }
            }
            return new Data { { "code", code }, { "value", point.Value } };
        }).ToList();
        if (IsStrip(profile))
        {
            var brightness = Brightness(profile, values);
            if (brightness.HasValue) status.Add(new Data { { "code", "led_brightness" }, { "value", brightness.Value } });
        }
        return status;
    }

    public void Send(string id, string code, object value)
    {
        var profile = profiles[id];
        var args = Arguments(profile, "send");
        args.Add("dps", Command(profile, lastRead[id], code, value));
        if (!Equals(Invoke(args), true)) throw new InvalidOperationException("Команда не подтверждена.");
    }

    internal static Data Command(LanProfile profile, Data status, string code, object value)
    {
        if (code == "switch_1" && profile.DeviceType != 3 && value is bool && TuyaCloud.Read(status, Relay(profile)) is bool)
            return new Data { { Relay(profile), value } };
        if (!IsStrip(profile)) throw new InvalidOperationException("Для этого устройства команда недоступна.");
        var color = ColorData(profile, status);
        var limit = ColorMax(profile);
        var light = value as LightSetting;
        if (code == "led_color" && light != null && color != null)
        {
            var saturation = (int)Math.Round(limit * light.Saturation / 100.0);
            var brightness = (int)Math.Round(limit * light.Brightness / 100.0);
            return ColorCommand(profile, status, EncodeColor(profile, light.Hue, saturation, brightness));
        }
        if (code == "led_brightness" && value is int && (int)value >= 1 && (int)value <= 100)
        {
            int level = Math.Max(profile.DeviceType == 1 ? 10 : 25, (int)Math.Round(limit * (int)value / 100.0));
            if (IsColorMode(profile, status) || (color != null && !(TuyaCloud.Read(status, BrightnessDp(profile)) is int)))
            {
                if (color == null) throw new InvalidOperationException("Устройство не передало текущий цвет.");
                string updated;
                if (profile.DeviceType == 1)
                    updated = color.Substring(0, 8) + level.ToString("x4");
                else
                {
                    int h = Convert.ToInt32(color.Substring(6, 4), 16);
                    int s = Convert.ToInt32(color.Substring(10, 2), 16);
                    updated = EncodeColor(profile, h, s, level);
                }
                return ColorCommand(profile, status, updated);
            }
            if (TuyaCloud.Read(status, BrightnessDp(profile)) is int)
            {
                var settings = new Data { { BrightnessDp(profile), level } };
                if (TuyaCloud.Read(status, ModeDp(profile)) is string) settings.Add(ModeDp(profile), "white");
                return settings;
            }
        }
        if (code == "led_color" && value is System.Drawing.Color && color != null)
        {
            var rgb = (System.Drawing.Color)value;
            var high = Math.Max(rgb.R, Math.Max(rgb.G, rgb.B));
            var low = Math.Min(rgb.R, Math.Min(rgb.G, rgb.B));
            int hue = (int)Math.Round(rgb.GetHue()) % 360;
            int saturation = high == 0 ? 0 : (int)Math.Round(limit * (high - low) / (double)high);
            int brightness = Math.Max(1, (int)Math.Round(limit * Math.Max(1, Brightness(profile, status) ?? 100) / 100.0));
            return ColorCommand(profile, status, EncodeColor(profile, hue, saturation, brightness));
        }
        throw new InvalidOperationException("Для этого устройства команда недоступна.");
    }

    private static Data ColorCommand(LanProfile profile, Data status, string value)
    {
        var settings = new Data { { ColorDp(profile), value } };
        if (TuyaCloud.Read(status, ModeDp(profile)) is string) settings.Add(ModeDp(profile), "colour");
        return settings;
    }

    private static string EncodeColor(LanProfile profile, int hue, int saturation, int brightness)
    {
        if (profile.DeviceType == 1) return hue.ToString("x4") + saturation.ToString("x4") + brightness.ToString("x4");
        double chroma = brightness * saturation / 255.0;
        double secondary = chroma * (1 - Math.Abs(hue / 60.0 % 2 - 1));
        double offset = brightness - chroma;
        var components = new[] { chroma, secondary, 0.0 };
        int[,] sectors = { { 0, 1, 2 }, { 1, 0, 2 }, { 2, 0, 1 }, { 2, 1, 0 }, { 1, 2, 0 }, { 0, 2, 1 } };
        var sector = (hue % 360) / 60;
        var rgb = string.Concat(Enumerable.Range(0, 3).Select(i => ((int)Math.Round(components[sectors[sector, i]] + offset)).ToString("x2")));
        return rgb + hue.ToString("x4") + saturation.ToString("x2") + brightness.ToString("x2");
    }

    private static Data Arguments(LanProfile profile, string action)
    {
        return new Data { { "action", action }, { "id", profile.Id }, { "key", profile.Key },
            { "host", profile.Host }, { "version", profile.Version } };
    }

    internal static Data[] Discover()
    {
        return TuyaCloud.Rows(Invoke(new Data { { "action", "discover" } }))
            .Where(device => TuyaCloud.Str(device, "id").Length > 0 && LanProfile.IsIPv4(TuyaCloud.Str(device, "ip")))
            .OrderBy(device => TuyaCloud.Str(device, "ip"), StringComparer.Ordinal)
            .ToArray();
    }

    private static readonly object workerGate = new object();
    private static Process worker;
    internal static void StopWorker()
    {
        lock(workerGate) { StopWorkerCore(); }
    }
    private static void StopWorkerCore()
    {
        if(worker==null)return;
        try { if(!worker.HasExited)worker.Kill(); } catch(InvalidOperationException) { }
        worker.Dispose(); worker=null;
    }
    private static object Invoke(Data args)
    {
        lock(workerGate)
        {
            var directory=Path.Combine(Path.GetDirectoryName(typeof(TuyaLan).Assembly.Location),"lan");
            var bridge=Path.Combine(directory,"bridge.cjs");
            var runtime=Path.Combine(directory,"runtime","node.exe");
            if(!File.Exists(bridge)||!Directory.Exists(Path.Combine(directory,"node_modules","@apocaliss92","nodetuya")))
                throw new InvalidOperationException("Распакуйте приложение целиком, вместе с папкой lan.");
            if(worker==null || worker.HasExited)
            {
                StopWorkerCore();
                var start=new ProcessStartInfo {
                    FileName=File.Exists(runtime)?runtime:"node.exe", Arguments="\""+bridge+"\"",
                    WorkingDirectory=directory,UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                    StandardOutputEncoding=Encoding.UTF8
                };
                start.EnvironmentVariables.Remove("NODE_OPTIONS");start.EnvironmentVariables.Remove("NODE_PATH");
                worker=Process.Start(start);
                // Drain without retaining an unbounded stderr buffer.
                worker.ErrorDataReceived+=delegate {};worker.BeginErrorReadLine();
            }
            string response;
            try
            {
                worker.StandardInput.WriteLine(new JavaScriptSerializer().Serialize(args));
                worker.StandardInput.Flush();
                var read=worker.StandardOutput.ReadLineAsync();
                if(!read.Wait(14000))throw new TimeoutException("Локальное устройство не ответило. Проверьте IP и Wi-Fi.");
                response=read.GetAwaiter().GetResult();
                if(string.IsNullOrWhiteSpace(response))throw new IOException("Локальный модуль завершился. Следующий запрос создаст новое соединение.");
            }
            catch { StopWorkerCore();throw; }
            var envelope=new JavaScriptSerializer().Deserialize<Data>(response);
            var error=TuyaCloud.Str(envelope,"error");
            if(error.Length>0)throw new InvalidOperationException("LAN: "+error+". Проверьте IP, Local Key и версию протокола.");
            return TuyaCloud.Read(envelope,"result");
        }
    }
}
