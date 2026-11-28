using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Data = System.Collections.Generic.Dictionary<string, object>;

internal interface ITuya
{
    IEnumerable<Data> Devices();
    Data Specification(string id);
    IEnumerable<Data> Status(string id);
    void Send(string id, string code, object value);
}

internal sealed class TuyaCloud : ITuya
{
    internal static readonly string[] Regions =
        { "Центральная Европа", "Западная Европа", "Запад США", "Восток США", "Индия", "Китай", "Сингапур" };
    private static readonly string[] Hosts =
        { "openapi.tuyaeu.com", "openapi-weaz.tuyaeu.com", "openapi.tuyaus.com",
          "openapi-ueaz.tuyaus.com", "openapi.tuyain.com", "openapi.tuyacn.com", "openapi-sg.iotbing.com" };
    private readonly string host, clientId, secret, uid;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8000000 };
    private string token;
    private DateTime expires;

    internal TuyaCloud(int region, string clientId, string secret, string uid)
    {
        host = Hosts[region];
        this.clientId = clientId;
        this.secret = secret;
        this.uid = uid;
    }

    internal static object Read(Data data, string key)
    {
        object value;
        return data.TryGetValue(key, out value) ? value : null;
    }

    internal static string Str(Data data, string key)
    {
        return Convert.ToString(Read(data, key), CultureInfo.InvariantCulture);
    }

    internal static IEnumerable<Data> Rows(object value)
    {
        var rows = value as System.Collections.IList;
        if (rows == null) yield break;
        foreach (var row in rows)
            if (row is Data) yield return (Data)row;
    }

    internal static Data Metadata(Data row)
    {
        var value = Read(row, "values");
        if (value is Data) return (Data)value;
        try { return new JavaScriptSerializer().Deserialize<Data>(value as string ?? "{}") ?? new Data(); }
        catch (ArgumentException) { return new Data(); }
        catch (InvalidOperationException) { return new Data(); }
    }

    private static string Hex(byte[] bytes)
    {
        return BitConverter.ToString(bytes).Replace("-", "");
    }

    internal static string Signature(string id, string key, string token, string time, string nonce,
        string method, string path, byte[] body)
    {
        string hash;
        using (var sha = SHA256.Create()) hash = Hex(sha.ComputeHash(body)).ToLowerInvariant();
        var message = id + token + time + nonce + method + "\n" + hash + "\n\n" + path;
        using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key)))
            return Hex(hmac.ComputeHash(Encoding.UTF8.GetBytes(message)));
    }

    private object Request(string method, string path, string payload, string accessToken)
    {
        var body = Encoding.UTF8.GetBytes(payload ?? "");
        var time = ((long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds)
            .ToString(CultureInfo.InvariantCulture);
        var nonce = Guid.NewGuid().ToString("N");
        var request = (HttpWebRequest)WebRequest.Create("https://" + host + path);
        request.Method = method;
        request.AllowAutoRedirect = false;
        request.Timeout = request.ReadWriteTimeout = 12000;
        request.Headers["client_id"] = clientId;
        request.Headers["t"] = time;
        request.Headers["nonce"] = nonce;
        request.Headers["sign_method"] = "HMAC-SHA256";
        request.Headers["sign"] = Signature(clientId, secret, accessToken, time, nonce, method, path, body);
        if (accessToken != null) request.Headers["access_token"] = accessToken;
        if (payload != null)
        {
            request.ContentType = "application/json; charset=utf-8";
            request.ContentLength = body.Length;
            using (var stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
        }
        using (var response = (HttpWebResponse)request.GetResponse())
        using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
        {
            var envelope = json.Deserialize<Data>(reader.ReadToEnd());
            if (Equals(Read(envelope, "success"), true)) return Read(envelope, "result");
            throw new TuyaException(Str(envelope, "code"), Str(envelope, "msg"));
        }
    }

    private void Authenticate()
    {
        var result = (Data)Request("GET", "/v1.0/token?grant_type=1", null, null);
        token = Str(result, "access_token");
        if (token.Length == 0) throw new InvalidOperationException("Tuya не вернула токен доступа.");
        expires = DateTime.UtcNow.AddSeconds(Convert.ToInt32(Read(result, "expire_time")) - 30);
    }

    private object Call(string method, string path, string payload = null)
    {
        if (token == null || DateTime.UtcNow >= expires) Authenticate();
        try { return Request(method, path, payload, token); }
        catch (TuyaException error)
        {
            if (error.Code != "1010" && error.Code != "1011") throw;
            Authenticate();
            return Request(method, path, payload, token);
        }
    }

    private static string DevicePath(string id)
    {
        return "/v1.0/iot-03/devices/" + Uri.EscapeDataString(id);
    }

    public IEnumerable<Data> Devices()
    {
        var path = "/v1.0/users/" + Uri.EscapeDataString(uid) + "/devices";
        var seen = new HashSet<string>();
        const int pageSize = 50;
        for (int page = 1; ; page++)
        {
            var result = Call("GET", path + "?page_no=" + page.ToString(CultureInfo.InvariantCulture) + "&page_size=50");
            var items = result as System.Collections.IList;
            if (items == null)
                throw new InvalidOperationException("Tuya вернула неизвестный формат списка устройств.");
            var added = 0;
            foreach (var row in Rows(items))
            {
                var id = Str(row, "id");
                if (id.Length == 0 || !seen.Add(id)) continue;
                added++;
                yield return row;
            }
            if (items.Count < pageSize || added == 0) yield break;
        }
    }

    public Data Specification(string id) { return (Data)Call("GET", DevicePath(id) + "/specification"); }
    public IEnumerable<Data> Status(string id) { return Rows(Call("GET", DevicePath(id) + "/status")); }

    public void Send(string id, string code, object value)
    {
        var body = new Data { { "commands", new[] { new Data { { "code", code }, { "value", value } } } } };
        if (!Equals(Call("POST", DevicePath(id) + "/commands", json.Serialize(body)), true))
            throw new InvalidOperationException("Tuya не подтвердила приём команды.");
    }
}

internal sealed class TuyaException : Exception
{
    internal readonly string Code;
    internal TuyaException(string code, string message) : base("Tuya " + code + " · " + message) { Code = code; }
}

internal sealed class DemoSocket : ITuya
{
    private bool on = true;

    public IEnumerable<Data> Devices()
    {
        yield return new Data { { "id", "demo" }, { "name", "Aubess Smart Socket 20A/EM" }, { "online", true } };
    }

    public Data Specification(string id)
    {
        return new Data
        {
            { "functions", new[] { new Data { { "code", "switch_1" }, { "type", "Boolean" } } } },
            { "status", new[] {
                Meter("cur_power", 1, "W"), Meter("cur_voltage", 1, "V"), Meter("cur_current", 0, "mA")
            } }
        };
    }

    private static Data Meter(string code, int scale, string unit)
    {
        return new Data { { "code", code }, { "values", new Data { { "scale", scale }, { "unit", unit } } } };
    }

    public IEnumerable<Data> Status(string id)
    {
        yield return Point("switch_1", on);
        yield return Point("cur_power", on ? 427 : 0);
        yield return Point("cur_voltage", 2316);
        yield return Point("cur_current", on ? 184 : 0);
    }

    private static Data Point(string code, object value)
    {
        return new Data { { "code", code }, { "value", value } };
    }

    public void Send(string id, string code, object value)
    {
        if (code != "switch_1") throw new InvalidOperationException();
        on = (bool)value;
    }
}
