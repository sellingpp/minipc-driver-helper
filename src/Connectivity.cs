// Internet check and the Windows Wi-Fi list. "Online" means more than an adapter being up: right after a Wi-Fi driver is installed the
// adapter is up but not connected, and a LAN without internet is up too. A short request to Microsoft's catalog (the service this program
// needs), or to Windows' own connectivity test address, decides. No data is sent; only the reply status is read.
using System;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;

namespace SellingPoint {
/// <summary>The PC is online but secure (HTTPS) connections to Microsoft fail. <see cref="Clock"/>: the PC's date is wrong (usual after a format or a flat CMOS battery).</summary>
public sealed class SecureProblem {
 public bool Clock;public string Text;
}
public static class Connectivity {
 // Remembered from the last probes: did HTTPS fail on the certificate/TLS level, and what time does the server say it is (HTTP Date header)?
 static bool tlsFailed;static DateTime? serverUtc;
 internal static Func<DateTime> UtcNow=()=>DateTime.UtcNow;
 static void NoteDate(WebResponse response){DateTime d;string h=response==null?null:response.Headers["Date"];if(h!=null&&DateTime.TryParse(h,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AdjustToUniversal|System.Globalization.DateTimeStyles.AssumeUniversal,out d))serverUtc=d;}
 /// <summary>
 /// Call after <see cref="Online"/> returned true. Certificates are only valid between two dates, so a PC whose clock was reset
 /// reaches the internet but every download from Microsoft fails; drivers would just show as "not found". Null when HTTPS works.
 /// </summary>
 public static SecureProblem SecureProblem(){return Describe(tlsFailed,serverUtc,UtcNow());}
 public static SecureProblem Describe(bool tlsFailure,DateTime? server,DateTime local){
  if(!tlsFailure)return null;
  if(server.HasValue&&Math.Abs((server.Value-local).TotalHours)>24)
   return new SecureProblem{Clock=true,Text="이 PC의 날짜가 맞지 않아요 (PC 시계: "+local.ToLocalTime().ToString("yyyy-MM-dd")+", 실제: "+server.Value.ToLocalTime().ToString("yyyy-MM-dd")+"). 날짜가 틀리면 Microsoft 서버에 안전하게 연결할 수 없어서 드라이버를 받지 못해요. 날짜와 시간을 맞춘 뒤 [다시 검색]을 누르세요."};
  return new SecureProblem{Text="인터넷은 되지만 Microsoft 서버와 보안 연결(HTTPS)을 만들지 못했어요. PC의 날짜와 시간이 맞는지 확인하고, 백신·보안 프로그램의 'HTTPS 검사'나 회사 네트워크가 막고 있지 않은지 확인하세요."};
 }
 internal static Func<bool> AdapterUp=()=>{try{return NetworkInterface.GetIsNetworkAvailable();}catch{return false;}};
 internal static Func<string,int,bool> Reach=HttpReach;
 public static readonly string[] Probes={"https://www.catalog.update.microsoft.com/","http://www.msftconnecttest.com/connecttest.txt"};
 /// <summary>
 /// HTTPS: any answer from Microsoft's server counts (the certificate check already proved the real server). Plain HTTP (Windows' test address):
 /// only the exact test text counts — a hotel or café login page (captive portal) answers too, with a redirect or its own page.
 /// </summary>
 static bool HttpReach(string url,int timeoutMs){
  bool plain=url.StartsWith("http://",StringComparison.OrdinalIgnoreCase);
  try{
   ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
   var r=(HttpWebRequest)WebRequest.Create(url);r.Method=plain?"GET":"HEAD";r.Timeout=timeoutMs;r.ReadWriteTimeout=timeoutMs;r.AllowAutoRedirect=false;r.UserAgent=PackageTransfer.Agent+" (connectivity check)";
   using(var resp=(HttpWebResponse)r.GetResponse()){
    NoteDate(resp);
    if(!plain){tlsFailed=false;return (int)resp.StatusCode<500;}
    if(resp.StatusCode!=HttpStatusCode.OK)return false;
    using(var s=resp.GetResponseStream()){var buffer=new byte[64];int n=0,k;while(n<buffer.Length&&(k=s.Read(buffer,n,buffer.Length-n))>0)n+=k;return System.Text.Encoding.ASCII.GetString(buffer,0,n).StartsWith("Microsoft Connect Test",StringComparison.Ordinal);}
   }
  }catch(WebException ex){
   if(!plain)tlsFailed=ex.Status==WebExceptionStatus.TrustFailure||ex.Status==WebExceptionStatus.SecureChannelFailure;
   var resp=ex.Response as HttpWebResponse;if(resp!=null){NoteDate(resp);int code=(int)resp.StatusCode;resp.Close();if(!plain)tlsFailed=false;return !plain&&code<500;}return false;}
  catch{return false;}
 }
 /// <summary>Adapter up and one of Microsoft's addresses answers within the time limit.</summary>
 public static bool Online(int timeoutMs=6000){
  if(!AdapterUp())return false;
  foreach(string url in Probes)if(Reach(url,timeoutMs))return true;
  return false;
 }
 /// <summary>Open Windows' list of Wi-Fi networks (the taskbar flyout), else the Wi-Fi settings page.</summary>
 public static void OpenWifiList(){
  foreach(string target in new[]{"ms-availablenetworks:","ms-settings:network-wifi","ms-settings:network"}){
   try{Process.Start(new ProcessStartInfo(target){UseShellExecute=true});return;}catch{}
  }
 }
 public static void SelfTest(){
  var up=AdapterUp;var reach=Reach;
  try{
   AdapterUp=()=>false;Reach=(u,t)=>true;if(Online())throw new Exception("adapter down is offline");
   AdapterUp=()=>true;Reach=(u,t)=>false;if(Online())throw new Exception("unreachable is offline");
   int calls=0;Reach=(u,t)=>{calls++;return u.StartsWith("http://");};if(!Online()||calls!=2)throw new Exception("second probe used");
   var now=new DateTime(2019,1,1,12,0,0,DateTimeKind.Utc);var real=new DateTime(2026,11,13,12,0,0,DateTimeKind.Utc);
   if(Describe(false,real,now)!=null)throw new Exception("HTTPS working: no problem, whatever the clock says");
   var clock=Describe(true,real,now);if(clock==null||!clock.Clock||!clock.Text.Contains(now.ToLocalTime().ToString("yyyy-MM-dd"))||!clock.Text.Contains(real.ToLocalTime().ToString("yyyy-MM-dd")))throw new Exception("wrong clock named with both dates");
   var other=Describe(true,real,real.AddHours(3));if(other==null||other.Clock)throw new Exception("TLS failure with a correct clock is not a clock problem");
   if(Describe(true,null,now)==null||Describe(true,null,now).Clock)throw new Exception("TLS failure without a server date");
  }finally{AdapterUp=up;Reach=reach;}
  Console.WriteLine("PASS connectivity: adapter down / no answer = offline, fallback probe, wrong-clock / HTTPS-blocked explanation");
 }
}
}
