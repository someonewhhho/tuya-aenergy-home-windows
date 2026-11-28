using System;using System.IO;using System.Web.Script.Serialization;
internal sealed class HardwareOptions {
 public string JbdAddress {get;set;}
 public string ReferenceSocketName {get;set;}
 internal static HardwareOptions Parse(string text){
  var empty=new HardwareOptions {JbdAddress="",ReferenceSocketName=""};
  try{var value=new JavaScriptSerializer().Deserialize<HardwareOptions>(text);if(value==null)return empty;
   value.ReferenceSocketName=value.ReferenceSocketName??"";
   var address=(value.JbdAddress??"").Replace(":","").Replace("-","");ulong parsed;
   value.JbdAddress=address.Length==12&&ulong.TryParse(address,System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out parsed)?address:"";return value;
  }catch(ArgumentException){return empty;}catch(InvalidOperationException){return empty;}
 }
 internal static HardwareOptions Load(){try{var path=AppStorage.FilePath("hardware.json");return Parse(File.Exists(path)?File.ReadAllText(path):"{}");}catch(IOException){return Parse("{}");}catch(UnauthorizedAccessException){return Parse("{}");}}
 internal static int SelfTest(){if(Parse("null").JbdAddress!=""||Parse("bad").JbdAddress!=""||Parse("{\"JbdAddress\":\"001122334455\"}").JbdAddress!="001122334455"||Parse("{\"JbdAddress\":\"invalid\"}").JbdAddress!="")return 1;return 0;}
}
