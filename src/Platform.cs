// Operations that need Windows (device scan, SetupAPI, pnputil, WinVerifyTrust, restore points). The search and install engines call them only
// through these hooks, so the engine logic runs in the engine tests with fakes. Program.Main connects the real implementations.
using System;
using System.Collections.Generic;
using System.Threading;

namespace SellingPoint {
public static class Platform {
 static T Missing<T>(string name){throw new InvalidOperationException("Platform."+name+" is not connected");}
 /// <summary>Present devices with their installed driver (Backend.Scan).</summary>
 public static Func<List<Device>> Scan=()=>Missing<List<Device>>("Scan");
 /// <summary>Windows version (client only).</summary>
 public static Func<Version> OsVersion=()=>Missing<Version>("OsVersion");
 /// <summary>Windows' own compatibility check of the INFs in the given folders for one device (SetupAPI driver list with ranks).</summary>
 public static Func<Device,string[],CancellationToken,Action<string>,List<Candidate>> Match=(d,dirs,t,l)=>Missing<List<Candidate>>("Match");
 /// <summary>Install exactly this INF on the device (DiInstallDevice); returns true when Windows asks for a restart.</summary>
 public static Func<Candidate,bool,bool> Install=(c,quiet)=>Missing<bool>("Install");
 /// <summary>Run a console tool (pnputil, expand); output goes to the log; returns the exit code.</summary>
 public static Func<string,string,Action<string>,int> Run=(exe,args,log)=>Missing<int>("Run");
 /// <summary>Fingerprint of an INF file as used in <see cref="Candidate.Fingerprint"/>.</summary>
 public static Func<string,string> Hash=path=>DriverCatalog.Fingerprint(path);
 /// <summary>Download (or take from a local pack), verify and unpack a package of the signed DB; returns the unpacked folder.</summary>
 public static Func<DriverPackage,string,CancellationToken,Action<string>,Action<string>,bool,string> Prepare=(p,c,t,l,ph,off)=>Missing<string>("Prepare");
 /// <summary>Re-parse the DB package's INF and let Windows confirm it for the device; returns the candidate to install.</summary>
 public static Func<Device,PackageMatch,string,CancellationToken,Action<string>,Candidate> Compatible=(d,m,root,t,l)=>Missing<Candidate>("Compatible");
 /// <summary>Make a restore point right before installing; null on success, otherwise why not.</summary>
 public static Func<Action<string>,string> RestorePoint=log=>"복원 지점 기능이 연결되지 않았습니다";
 /// <summary>Export the installed third-party drivers (pnputil /export-driver *) to a folder.</summary>
 public static Action<string,Action<string>> Backup=(dir,log)=>Missing<int>("Backup");
 /// <summary>AMD's settings app (AMD Software: Adrenalin Edition) is installed; checked by its program file, so the optional tip disappears once it is there.</summary>
 public static Func<bool> AmdSoftwareInstalled=()=>System.IO.File.Exists(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"AMD","CNext","CNext","RadeonSoftware.exe"));
 /// <summary>Free bytes on the drive that holds <paramref name="path"/>; Int64.MaxValue when it cannot be told.</summary>
 public static Func<string,long> FreeSpace=path=>{try{return new System.IO.DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path))).AvailableFreeSpace;}catch{return Int64.MaxValue;}};
 /// <summary>Path of pnputil.exe.</summary>
 public static Func<string> Pnp=()=>"pnputil.exe";
 /// <summary>Quote a path for a command line (rejects quotes and line breaks).</summary>
 public static string Quote(string arg){if(arg.IndexOf('"')>=0||arg.IndexOf('\r')>=0||arg.IndexOf('\n')>=0)throw new ArgumentException("잘못된 경로");return "\""+arg.TrimEnd('\\')+"\"";}
}
}
