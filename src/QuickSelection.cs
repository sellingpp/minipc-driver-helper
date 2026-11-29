using System;
using System.Collections.Generic;
using System.Linq;
namespace SellingPoint {
public static class QuickSelection {
 // Select only unambiguous exact-HWID matches. WUA has already checked applicability.
 // Do not automatically target disabled or device-error hardware.
 public static HashSet<string> Select(List<OnlineDriver> rows,List<Device> devices){
  var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  var eligible=rows.GroupBy(r=>r.Key).Select(g=>g.First()).ToList();
  foreach(var row in eligible){
   if(OnlineDrivers.Firmware(row.Class,row.Title))continue;
   var matched=devices.Where(d=>(d.HardwareIds??new string[0]).Any(id=>DriverCatalog.Normalize(id)==DriverCatalog.Normalize(row.HardwareId))).ToList();
   if(matched.Count==0||matched.Any(d=>d.Problem!=0&&d.Problem!=28))continue;
   bool ambiguous=matched.Any(d=>eligible.Count(other=>OnlineDrivers.MatchDevices(other.HardwareId,new[]{d}).Count>0)>1);
   if(!ambiguous)result.Add(row.Key);
  }
  return result;
 }
}

}
