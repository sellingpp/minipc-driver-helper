using System;using System.IO;using System.Linq;using System.Runtime.InteropServices;using System.Threading;
namespace SellingPoint {
public static class PackageWindows {
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct TrustFile {public uint Size;public IntPtr Path,Handle,Subject;}
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct TrustData {public uint Size;public IntPtr Callback,Client;public uint UI,Revocation,Choice;public IntPtr File;public uint Action;public IntPtr State,Url;public uint Flags,Context;public IntPtr SignatureSettings;}
 [DllImport("wintrust.dll",ExactSpelling=true,PreserveSig=true)] static extern int WinVerifyTrust(IntPtr window,[In] ref Guid action,ref TrustData data);
 public static void VerifyCatalog(string path,bool offline){
  var file=new TrustFile{Size=(uint)Marshal.SizeOf(typeof(TrustFile)),Path=Marshal.StringToCoTaskMemUni(path)};IntPtr ptr=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(TrustFile)));Marshal.StructureToPtr(file,ptr,false);
  // Generic Authenticode trust on CAT; package member/driver policy is checked by Windows when staging.
  // Online: full-chain revocation check (WTD_REVOKE_WHOLECHAIN, chain excluding root).
  // Offline: a freshly installed PC has no cached CRL/OCSP data, so a revocation check can only fail. Signature and chain to a trusted root are still
  // verified (WTD_REVOKE_NONE + WTD_CACHE_ONLY_URL_RETRIEVAL, no network), and Windows verifies the driver signature again when pnputil stages it.
  var data=new TrustData{Size=(uint)Marshal.SizeOf(typeof(TrustData)),UI=2,Revocation=offline?0u:1u,Choice=1,File=ptr,Action=1,Flags=offline?0x1000u:0x80u};Guid action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
  try{int code=WinVerifyTrust(new IntPtr(-1),ref action,ref data);if(code!=0)throw new InvalidDataException("드라이버 카탈로그 서명/신뢰 확인 실패: "+Path.GetFileName(path)+" (0x"+unchecked((uint)code).ToString("X8")+")");}
  finally{data.Action=2;WinVerifyTrust(new IntPtr(-1),ref action,ref data);Marshal.FreeHGlobal(ptr);Marshal.FreeCoTaskMem(file.Path);}
 }
 public static string Prepare(DriverPackage p,string cache,CancellationToken token,Action<string> log,Action<string> progress,bool offline){
  // Bundled offline-pack first, then the verified local cache; the official download is used only when online and nothing local matches.
  string archive=PackageOffline.ResolveAny(p,TierSearch.PackRoots(AppDomain.CurrentDomain.BaseDirectory),cache,offline,token,progress);string root=PackageTransfer.FilePath(cache,"x-"+p.Sha256.Substring(0,12)+"-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(root);
  try{
   progress("압축 해제 · "+p.Title);if(p.Format=="zip")PackageTransfer.ExtractZip(p,archive,root,token);else{PackageTransfer.CheckCab(p,archive);string expand=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","expand.exe");Backend.RequireSuccess(Backend.Run(expand,"-F:* "+Backend.Quote(archive)+" "+Backend.Quote(root),log));}
   token.ThrowIfCancellationRequested();PackageTransfer.VerifyTree(p,root);progress("전자서명 확인 · "+p.Title);
   foreach(var cat in p.Files.Where(f=>f.Path.EndsWith(".cat",StringComparison.OrdinalIgnoreCase))){token.ThrowIfCancellationRequested();VerifyCatalog(PackageTransfer.FilePath(root,cat.Path),offline);}
   return root;
  }catch{try{Directory.Delete(root,true);}catch{}throw;}
 }
 public static Candidate Compatible(Device device,PackageMatch match,string root,CancellationToken token,Action<string> log){
  string inf=PackageTransfer.FilePath(root,match.Driver.Inf);PackageTransfer.VerifyFile(inf,match.Driver.Hash,match.Package.Files.First(f=>f.Path.Equals(match.Driver.Inf,StringComparison.OrdinalIgnoreCase)).Bytes);
  var actual=DriverCatalog.Parse(File.ReadAllText(inf),match.Driver.Inf,match.Driver.Hash);var os=Backend.OsVersion();if(!actual.Models.Any(m=>DriverCatalog.Score(m,device.HardwareIds,device.CompatibleIds,os)!=Int32.MaxValue))throw new InvalidDataException("다운로드한 INF가 현재 장치/Windows와 일치하지 않습니다.");
  var list=Native.Match(device,new[]{Path.GetDirectoryName(inf)},token,log);var candidate=list.FirstOrDefault(c=>Path.GetFullPath(c.Path).Equals(inf,StringComparison.OrdinalIgnoreCase));if(candidate==null)throw new InvalidDataException("Windows 호환성 검사를 통과하지 못했습니다: "+device.Name);Version expected,actualVersion;if(!Version.TryParse(match.Driver.DriverVersion,out expected)||!Version.TryParse(candidate.Version,out actualVersion)||expected!=actualVersion)throw new InvalidDataException("DB와 Windows가 확인한 드라이버 버전이 다릅니다.");return candidate;
 }
}
}
