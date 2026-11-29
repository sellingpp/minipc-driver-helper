// Command-line options and exit code of the full-auto mode (see AutoMode.cs). Kept free of UI code so the engine tests can cover it.
using System;
using System.Linq;

namespace SellingPoint {
public sealed class AutoOptions {
 public bool Install=true,Reboot,Close,AcceptTerms;public int MaxRounds=3;
 /// <summary>--auto, --auto-preview, --reboot, --close, --accept-terms, --rounds=N (also --rounds:N)</summary>
 public static AutoOptions Parse(string[] args){
  if(args==null)return null;var a=args.Select(x=>(x??"").Trim().ToLowerInvariant()).ToList();
  bool auto=a.Contains("--auto"),preview=a.Contains("--auto-preview");if(!auto&&!preview)return null;
  var o=new AutoOptions{Install=!preview,Reboot=a.Contains("--reboot"),Close=a.Contains("--close"),AcceptTerms=a.Contains("--accept-terms")};
  // --rounds:N, --rounds=N, or "--rounds N" (PowerShell splits "--rounds:N" into two arguments on the first-build path)
  for(int i=0;i<a.Count;i++){
   string value=a[i].StartsWith("--rounds:")||a[i].StartsWith("--rounds=")?a[i].Substring(9):a[i]=="--rounds"&&i+1<a.Count?a[i+1]:null;
   int n;if(value!=null&&Int32.TryParse(value,out n))o.MaxRounds=Math.Max(1,Math.Min(5,n));
  }
  return o;
 }
 /// <summary>Install result texts (PackageOutcome / Windows Update rows) that count as installed: confirmed, waiting for the restart, or
 /// accepted by Windows Update. Everything else (skipped, error, not confirmed) counts as "not installed".</summary>
 public static bool Applied(string result){result=result??"";return result=="적용 확인"||result.StartsWith("재부팅 후 확인")||result.StartsWith("설치 요청 완료");}
 public static int ExitCode(int installed,int notInstalled,bool reboot,bool error){return Math.Min(installed,0xFFFF)|(Math.Min(notInstalled,0x1FFF)<<16)|(error?1<<29:0)|(reboot?1<<30:0);}
}
}
