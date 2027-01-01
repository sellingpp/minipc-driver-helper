// Windows-only helpers of the program (WMI, PowerShell restore point, pnputil, shutdown) and the wiring of the engine hooks (Platform).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;

namespace SellingPoint {
public static class SystemTools {
 /// <summary>Connect the engines to Windows (called once at start-up).</summary>
 public static void Connect(){
  Platform.Scan=Backend.Scan;Platform.OsVersion=Backend.OsVersion;Platform.Match=Native.Match;Platform.Install=(c,quiet)=>Native.InstallSelected(c,quiet);
  Platform.Run=(exe,args,log)=>Backend.Run(exe,args,log);Platform.Hash=Native.Hash;Platform.Pnp=()=>Backend.Pnp;
  Platform.Prepare=PackageWindows.Prepare;Platform.Compatible=PackageWindows.Compatible;Platform.RestorePoint=RestorePoint;Platform.Backup=Backup;
  CatalogLive.VerifyCatalog=p=>PackageWindows.VerifyCatalog(p,false);
  InstallEngine.LocationWarning=items=>{
   var targets=items.Select(i=>i.Device).Distinct().ToList();
   return InstallSafety.Warning(InstallSafety.Where(AppDomain.CurrentDomain.BaseDirectory,Environment.GetFolderPath(Environment.SpecialFolder.Windows),r=>new DriveInfo(r).DriveType),targets,items.Any(i=>i.Network));
  };
 }
 /// <summary>
 /// PowerShell for a fresh restore point. Windows 8+ silently skips a restore point when another was made in the last 24 hours unless
 /// SystemRestorePointCreationFrequency allows it (documented by Microsoft for SRSetRestorePoint/Checkpoint-Computer), so the value is set to 0
 /// for this one call and put back exactly as it was afterwards. System protection itself is never switched on or off.
 /// </summary>
 public static string RestorePointScript(string type,bool acceptRecent){
  return @"$ErrorActionPreference='Stop'; $k='HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore'; $n='SystemRestorePointCreationFrequency'; $had=$false; $old=$null; "
   +@"try { $old=(Get-ItemProperty -Path $k -Name $n -ErrorAction Stop).$n; $had=$true } catch {}; $set=$false; $code=1; $msg=''; "
   +@"try { try { New-ItemProperty -Path $k -Name $n -PropertyType DWord -Value 0 -Force | Out-Null; $set=$true } catch {}; "
   +@"$before=@(Get-ComputerRestorePoint -ErrorAction SilentlyContinue | ForEach-Object { $_.SequenceNumber }); "
   +@"Checkpoint-Computer -Description 'SellingPoint Driver Helper' -RestorePointType "+type+"; "
   +@"$new=@(Get-ComputerRestorePoint -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.SequenceNumber }); "
   +@"if($new.Count -gt 0){ $code=0; $msg='CREATED' } else { $code=2; $msg='NOT_CREATED' } } catch { $code=1; $msg=$_.Exception.Message } "
   +@"finally { if($set){ try { if($had){ Set-ItemProperty -Path $k -Name $n -Value $old } else { Remove-ItemProperty -Path $k -Name $n -ErrorAction SilentlyContinue } } catch {} } }; "
   +(acceptRecent?@"if($code -ne 0){ $cut=(Get-Date).AddHours(-24); $recent=@(Get-ComputerRestorePoint -ErrorAction SilentlyContinue | Where-Object { [Management.ManagementDateTimeConverter]::ToDateTime($_.CreationTime) -gt $cut }); if($recent.Count -gt 0){ $code=0; $msg='RECENT' } }; ":"")
   +@"Write-Output $msg; exit $code";
 }
 static int RunRestorePoint(string type,bool acceptRecent,List<string> lines,Action<string> log){
  string ps=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","WindowsPowerShell","v1.0","powershell.exe");
  return Backend.Run(ps,"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(RestorePointScript(type,acceptRecent))),l=>{lock(lines)lines.Add(l);log(l);},10*60*1000);
 }
 /// <summary>A fresh DEVICE_DRIVER_INSTALL restore point right before installing (a restore point from the last 24 hours is the fallback). Null on success.</summary>
 public static string RestorePoint(Action<string> log){
  var lines=new List<string>();int exit;
  try{exit=RunRestorePoint("DEVICE_DRIVER_INSTALL",true,lines,log);}catch(Exception ex){return ex.Message;}
  lock(lines){if(exit==0){log(lines.Any(l=>l.Contains("RECENT"))?"새 복원 지점은 만들지 못했지만 최근 24시간 안의 복원 지점이 있어 그것을 사용합니다.":"설치 직전 복원 지점을 만들었습니다.");return null;}
   return exit==2?"Windows가 새 복원 지점을 만들지 않았습니다.":RestoreReason(lines);}
 }
 /// <summary>The one line Windows gave as the reason. The tool's own command line (a very long encoded script) and PowerShell's progress records
 /// are left out: on a new Windows, where System Protection is off, they filled the whole question box with unreadable text.</summary>
 public static string RestoreReason(IEnumerable<string> lines){
  string reason=(lines??new string[0]).Select(l=>(l??"").Trim()).FirstOrDefault(l=>l.Length>0&&!l.StartsWith("powershell.exe",StringComparison.OrdinalIgnoreCase)&&!l.StartsWith("#<")&&!l.StartsWith("<")&&!l.StartsWith("종료 코드")&&l!="NOT_CREATED");
  if(reason==null)return "Windows가 이유를 알려 주지 않았습니다.";
  return reason.Length>200?reason.Substring(0,200)+"…":reason;
 } /// <summary>Restore point on request (menu): MODIFY_SETTINGS type, no fallback.</summary>
 public static string ManualRestorePoint(Action<string> log){
  var lines=new List<string>();int exit=RunRestorePoint("MODIFY_SETTINGS",false,lines,log);
  return exit==0?null:"복원 지점을 만들지 못했습니다. 시스템 보호(제어판 > 시스템 > 시스템 보호)가 켜져 있는지 확인하세요. "+RestoreReason(lines);
 }
 public static void Backup(string path,Action<string> log){Directory.CreateDirectory(path);Backend.RequireSuccess(Backend.Run(Backend.Pnp,"/export-driver * "+Backend.Quote(path),log));log("백업 위치: "+path);}
 /// <summary>Maker and model of this PC from the firmware (the mainboard's name when the firmware only has a placeholder).</summary>
 public static KeyValuePair<string,string> MakerModel(){
  string maker="",model="";
  try{using(var q=new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem"))using(var rows=q.Get())foreach(ManagementObject row in rows)using(row){maker=Convert.ToString(row["Manufacturer"]);model=Convert.ToString(row["Model"]);break;}}catch{}
  if(Diagnostics.PlaceholderName(maker)||Diagnostics.PlaceholderName(model))
   try{using(var q=new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard"))using(var rows=q.Get())foreach(ManagementObject row in rows)using(row){string m=Convert.ToString(row["Manufacturer"]),p=Convert.ToString(row["Product"]);if(Diagnostics.PlaceholderName(maker)&&!Diagnostics.PlaceholderName(m))maker=m;if(Diagnostics.PlaceholderName(model)&&!Diagnostics.PlaceholderName(p))model=p;break;}}catch{}
  return new KeyValuePair<string,string>(Diagnostics.PlaceholderName(maker)?"":Diagnostics.Redact(maker,"","",""),Diagnostics.PlaceholderName(model)?"":Diagnostics.Redact(model,"","",""));
 }
 /// <summary>CPU name as Windows shows it ("AMD Ryzen 5 5625U with Radeon Graphics"); "" when unknown.</summary>
 public static string ProcessorName(){try{return Diagnostics.Redact(Convert.ToString(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",""))??"","","","").Trim();}catch{return "";}}
 /// <summary>Device list of this PC (hardware IDs, problem codes, installed driver, Windows version, maker/model). No user or network data.</summary>
 public static DiagnosticReport CollectReport(string registeredModel,List<Device> devices){
  var r=new DiagnosticReport{RegisteredModel=registeredModel,CreatedUtc=DateTime.UtcNow.ToString("o"),Architecture=Environment.Is64BitOperatingSystem?"x64":"x86",PackageDbSha256=PackageTrust.ManifestSha256};
  try{r.WindowsVersion=Backend.OsVersion().ToString();}catch{r.WindowsVersion="확인 불가";}
  var mm=MakerModel();r.Manufacturer=mm.Key;r.Processor=ProcessorName();r.Model=mm.Value.Length>0?mm.Value:"확인 불가";
  int n=0;foreach(var d in devices??Backend.Scan())r.Devices.Add(new DiagnosticDevice{Number=++n,ProblemCode=d.Problem,Class=d.Class,DriverVersion=d.Version,DriverInf=Path.GetFileName(d.Inf??""),DriverProvider=d.Provider,HardwareIds=Diagnostics.SafeIds(d.HardwareIds),CompatibleIds=Diagnostics.SafeIds(d.CompatibleIds),DriverDate=d.InstalledDate==DateTime.MinValue?null:d.InstalledDate.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),OriginalInf=String.IsNullOrEmpty(d.OriginalInf)?null:Path.GetFileName(d.OriginalInf),MatchingId=Diagnostics.SafeMatch(d.MatchingId),DriverRank=d.InstalledRank>=0?(int?)d.InstalledRank:null});
  return r;
 }
 public static string WindowsName(Version v){if(v==null)return "Windows";int b=v.Build;string name=b>=22000?"Windows 11":"Windows 10";string rel=b>=28000?"26H1":b>=26200?"25H2":b>=26100?"24H2":b>=22631?"23H2":b>=22621?"22H2":b>=22000?"21H2":b>=19045?"22H2":b>=19044?"21H2":b>=19041?"2004":"";return name+(rel.Length>0?" "+rel:"")+" ("+b+")";}
 /// <summary>Restart in <paramref name="seconds"/> s (can still be cancelled with "shutdown /a").</summary>
 /// <summary>Cancel a restart started with <see cref="Reboot"/> (shutdown /a).</summary>
 public static void CancelReboot(){Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"shutdown.exe"),"/a"){UseShellExecute=false,CreateNoWindow=true});}
 public static void Reboot(int seconds){Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"shutdown.exe"),"/r /t "+seconds+" /c \"셀링포인트 드라이버 도우미: 드라이버 설치를 마치기 위해 재부팅합니다.\""){UseShellExecute=false,CreateNoWindow=true});}
 public static void Open(string target,string args=null){try{Process.Start(new ProcessStartInfo(target,args??""){UseShellExecute=true});}catch(Exception ex){System.Windows.Forms.MessageBox.Show(ex.Message,"열기 실패");}}
}
}
