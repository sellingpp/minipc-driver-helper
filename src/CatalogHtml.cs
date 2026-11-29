// Microsoft Update Catalog page parsing, shared by the program's live catalog lookup (CatalogLive.cs) and the maintainer's
// model DB builder (tools/ModelDbBuilder.cs). Pure string handling, no network: callers fetch the pages.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace SellingPoint {
/// <summary>One search result row. Columns other than Id/Title are empty when the page only carries the title link.</summary>
public sealed class CatalogRow {
 public string Id,Title,Products,Classification,LastUpdated,Version,Size;
 public DateTime Updated {get{return CatalogHtml.ParseDate(LastUpdated);}}
 /// <summary>Exact package size when the row carries the hidden byte count ("6.9 MB 7244024"), else the rounded size; 0 = unknown.</summary>
 public long Bytes {get{return CatalogHtml.ParseSize(Size);}}
}
public sealed class CatalogEntry {
 public string Id,Title,Provider,Version,Date,Class,Architecture,Products;public string[] HardwareIds;
 /// <summary>Package size in bytes (from the search row when known); 0 = unknown.</summary>
 public long Bytes;
 /// <summary>The detail page shows at most 300 hardware IDs (checked on the live site); a longer list is cut off, so "not listed" is not proof of "not supported".</summary>
 public bool Truncated {get{return HardwareIds!=null&&HardwareIds.Length>=300;}}
 public DateTime Released {get{return CatalogHtml.ParseDate(Date);}}
 public Version ParsedVersion {get{Version v;return System.Version.TryParse(Version??"",out v)?v:new Version(0,0);}}
}
/// <summary>The single file behind a catalog entry, with the hashes the download dialog publishes (hex, lower case; null when absent).</summary>
public sealed class CatalogDownload {public string Url,Sha256,Sha1;}
public static class CatalogHtml {
 public const string Base="https://www.catalog.update.microsoft.com/";
 const string Guid=@"[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}";
 static string Text(string html){return Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html??"","<[^>]+>"," ")),@"\s+"," ").Trim();}
 /// <summary>Catalog dates are US style (M/d/yyyy).</summary>
 public static DateTime ParseDate(string value){DateTime d;return DateTime.TryParse(value??"",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out d)?d:DateTime.MinValue;}
 /// <summary>Inner HTML of the element carrying id="<paramref name="id"/>", following nested tags of the same name.</summary>
 public static string Inner(string html,string id){
  var m=Regex.Match(html,"<([a-zA-Z0-9]+)[^>]*\\bid=[\"']"+Regex.Escape(id)+"[\"'][^>]*>");if(!m.Success)return null;
  string tag=m.Groups[1].Value;int start=m.Index+m.Length,depth=1,pos=start;var token=new Regex("<(/?)"+tag+"\\b[^>]*>",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  while(depth>0){var t=token.Match(html,pos);if(!t.Success)return html.Substring(start);if(t.Groups[1].Value=="/")depth--;else if(!t.Value.EndsWith("/>"))depth++;pos=t.Index+t.Length;if(depth==0)return html.Substring(start,t.Index-start);}
  return html.Substring(start);
 }
 public static string Value(string html,string id){return Text(Inner(html,id));}
 /// <summary>
 /// Result rows. The title link carries id="{update-guid}_link"; when the link sits in a table row, the following cells are read as
 /// Products, Classification, Last Updated, Version and Size (the catalog's column order). Firmware/BIOS rows are dropped.
 /// An unrecognised page fails closed instead of returning an empty list.
 /// </summary>
 public static List<CatalogRow> SearchRows(string html){
  html=html??"";var rows=new List<CatalogRow>();
  foreach(Match m in Regex.Matches(html,"id=[\"']("+Guid+")_link[\"'][^>]*>(.*?)</a>",RegexOptions.Singleline)){
   string title=Text(m.Groups[2].Value);if(Regex.IsMatch(title,@"\b(firmware|bios|uefi)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))continue;
   var row=new CatalogRow{Id=m.Groups[1].Value.ToLowerInvariant(),Title=title};
   int open=html.LastIndexOf("<tr",m.Index,StringComparison.OrdinalIgnoreCase),close=html.IndexOf("</tr>",m.Index,StringComparison.OrdinalIgnoreCase);
   int previousClose=html.LastIndexOf("</tr>",m.Index,StringComparison.OrdinalIgnoreCase);
   if(open>=0&&close>m.Index&&previousClose<open){
    var cells=Regex.Matches(html.Substring(open,close-open),"<td\\b[^>]*>(.*?)</td>",RegexOptions.Singleline|RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Cast<Match>().Select(c=>c.Groups[1].Value).ToList();
    int t=cells.FindIndex(c=>c.IndexOf(m.Groups[1].Value+"_link",StringComparison.OrdinalIgnoreCase)>=0);
    Func<int,string> cell=i=>t>=0&&t+i<cells.Count?Text(cells[t+i]):"";
    row.Products=cell(1);row.Classification=cell(2);row.LastUpdated=cell(3);row.Version=cell(4);row.Size=cell(5);
   }
   rows.Add(row);
  }
  if(rows.Count==0&&html.IndexOf("We did not find any results",StringComparison.OrdinalIgnoreCase)<0&&!Regex.IsMatch(html,"id=[\"']"+Guid+"_link[\"']"))throw new InvalidDataException("Catalog search page layout not recognised");
  return rows.GroupBy(r=>r.Id).Select(g=>g.First()).ToList();
 }
 public static CatalogEntry Detail(string html,string id,string title){
  string arch=Value(html,"archDiv");arch=arch.Contains(":")?arch.Substring(arch.IndexOf(':')+1).Trim():arch;
  string version=Value(html,"ScopedViewHandler_version");
  if(String.IsNullOrEmpty(arch)||String.IsNullOrEmpty(version))throw new InvalidDataException("Catalog detail page layout not recognised: "+id);
  string products=Value(html,"productsDiv");products=products.Contains(":")?products.Substring(products.IndexOf(':')+1).Trim():products;
  var ids=Regex.Split(Inner(html,"driverhwIDs")??"","<[^>]+>").Select(x=>WebUtility.HtmlDecode(x).Trim().ToUpperInvariant()).Where(x=>x.Contains("\\")&&x.Length<512&&!x.Contains(" ")).Distinct().OrderBy(x=>x).ToArray();
  return new CatalogEntry{Id=id,Title=title,Version=version,Architecture=arch,Products=products,HardwareIds=ids,Date=Value(html,"ScopedViewHandler_versionDate"),Class=Value(html,"ScopedViewHandler_driverClass"),Provider=Value(html,"ScopedViewHandler_driverProvider"),Bytes=ParseSize(Value(html,"ScopedViewHandler_size"))};
 }
 public static string DownloadUrl(string html){return Download(html).Url;}
 /// <summary>
 /// Download dialog script: files[0].url, plus files[0].sha256 and files[0].digest (SHA-1), both base64 (live site, 2026-10).
 /// Only single-file entries are accepted.
 /// </summary>
 public static CatalogDownload Download(string html){
  html=html??"";
  var urls=Regex.Matches(html,@"\.url\s*=\s*'([^']+)'").Cast<Match>().Select(m=>m.Groups[1].Value).Distinct().ToList();
  if(urls.Count!=1)throw new InvalidDataException("Multi-file or unknown download format ("+urls.Count+" files)");
  return new CatalogDownload{Url=urls[0],Sha256=Hex(html,"sha256",32),Sha1=Hex(html,"digest",20)};
 }
 static string Hex(string html,string field,int length){
  var values=Regex.Matches(html,@"\.files\[0\]\."+field+@"\s*=\s*'([A-Za-z0-9+/=]+)'").Cast<Match>().Select(m=>m.Groups[1].Value).Distinct().ToList();
  if(values.Count!=1)return null;
  try{byte[] b=Convert.FromBase64String(values[0]);return b.Length==length?BitConverter.ToString(b).Replace("-","").ToLowerInvariant():null;}catch(FormatException){return null;}
 }
 /// <summary>"6.9 MB 7244024" → 7244024 (hidden exact size); "6.9 MB" → 6.9×2^20; unknown → 0.</summary>
 public static long ParseSize(string text){
  text=(text??"").Trim();if(text.Length==0)return 0;
  var exact=Regex.Match(text,@"(?:^|\s)([0-9]{1,13})$");if(exact.Success)return Int64.Parse(exact.Groups[1].Value);
  var m=Regex.Match(text,@"([0-9]+(?:\.[0-9]+)?)\s*(KB|MB|GB)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);if(!m.Success)return 0;
  double v=Double.Parse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);string u=m.Groups[2].Value.ToUpperInvariant();
  return (long)(v*(u=="KB"?1024.0:u=="MB"?1048576.0:1073741824.0));
 }
 public static string DownloadDialogUrl(string id){string json="[{\"size\":0,\"languages\":\"\",\"uidInfo\":\""+id+"\",\"updateID\":\""+id+"\"}]";return Base+"DownloadDialog.aspx?updateIDs="+Uri.EscapeDataString(json);}
 public static string SearchUrl(string query){return Base+"Search.aspx?q="+Uri.EscapeDataString(query);}
 public static string DetailUrl(string id){return Base+"ScopedViewInline.aspx?updateid="+id;}
}
}
