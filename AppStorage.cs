using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
internal static class AppStorage {
 internal static readonly string Root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data");
 internal static string FilePath(string name){return Path.Combine(Root,name);}
 internal static void WriteText(string path,string value){WriteBytes(path,Encoding.UTF8.GetBytes(value));}
 internal static void WriteBytes(string path,byte[] value){
 Directory.CreateDirectory(Path.GetDirectoryName(path));string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
 try{using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(value,0,value.Length);f.Flush(true);}if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}
 }
 private static byte[] Key(){
 string path=FilePath("portable.key");if(!File.Exists(path)){byte[] key=new byte[64];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(key);WriteBytes(path,key);}
 byte[] result=File.ReadAllBytes(path);if(result.Length!=64)throw new CryptographicException("Повреждён portable.key");return result;
 }
 internal static byte[] Protect(byte[] plain){
 byte[] key=Key();try{using(var aes=Aes.Create()){aes.Key=key.Take(32).ToArray();aes.GenerateIV();byte[] cipher;using(var e=aes.CreateEncryptor())cipher=e.TransformFinalBlock(plain,0,plain.Length);
 byte[] payload=Encoding.ASCII.GetBytes("TDV1").Concat(aes.IV).Concat(cipher).ToArray();using(var mac=new HMACSHA256(key.Skip(32).ToArray()))return payload.Concat(mac.ComputeHash(payload)).ToArray();}}finally{Array.Clear(key,0,key.Length);}
 }
 internal static byte[] Unprotect(byte[] bytes){
 if(bytes.Length<68||Encoding.ASCII.GetString(bytes,0,4)!="TDV1")return ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);
 byte[] key=Key();try{int n=bytes.Length-32;using(var mac=new HMACSHA256(key.Skip(32).ToArray())){byte[] hash=mac.ComputeHash(bytes,0,n);int diff=0;for(int i=0;i<32;i++)diff|=hash[i]^bytes[n+i];if(diff!=0)throw new CryptographicException("Ключ подключения не подходит");}
 using(var aes=Aes.Create()){aes.Key=key.Take(32).ToArray();aes.IV=bytes.Skip(4).Take(16).ToArray();using(var d=aes.CreateDecryptor())return d.TransformFinalBlock(bytes,20,n-20);}}finally{Array.Clear(key,0,key.Length);}
 }
 internal static void Migrate(){Directory.CreateDirectory(Root);}
}
