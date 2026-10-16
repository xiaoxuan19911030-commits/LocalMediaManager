using LocalMediaManager.Bridge;
using System.Diagnostics;

if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Isolated Linux only.");
string root=Path.Combine(Path.GetTempPath(),"lmm-direct-delete-"+Guid.NewGuid().ToString("N"));
string media=Path.Combine(root,"media"), images=Path.Combine(root,"images");
Directory.CreateDirectory(media);Directory.CreateDirectory(images);
var service=new PermanentFileDeletion([media],images);
int checks=0;
async Task Refused(Func<Task> action) {
    bool refused=false;
    try { await action(); } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { refused=true; }
    if(!refused) throw new Exception("Expected safe refusal");
    checks++;
}
foreach(var path in new[]{Path.Combine(media,"part1.mp4"),Path.Combine(media,"part2.mp4"),Path.Combine(media,"movie.nfo"),Path.Combine(images,"poster.jpg")}) {
    await File.WriteAllTextAsync(path,"test-only");
    var plan=await service.InspectAsync(path,1,default);
    await service.DeleteAsync(path,plan.Ticket,1,1,default);
    await service.DeleteAsync(path,plan.Ticket,1,1,default);
    if(File.Exists(path)) throw new Exception("File survived successful delete");
    checks++;
}
string outside=Path.Combine(root,"outside.mp4");await File.WriteAllTextAsync(outside,"protected");
await Refused(()=>service.InspectAsync(outside,1,default));
await Refused(()=>service.InspectAsync(media+"/../outside.mp4",1,default));
string link=Path.Combine(media,"link.mp4");File.CreateSymbolicLink(link,outside);
await Refused(()=>service.InspectAsync(link,1,default));
string directoryLink=Path.Combine(media,"linked");Directory.CreateSymbolicLink(directoryLink,root);
await Refused(()=>service.InspectAsync(directoryLink+"/outside.mp4",1,default));
string hard=Path.Combine(media,"hard.mp4");
var ln=new ProcessStartInfo("ln");ln.ArgumentList.Add(outside);ln.ArgumentList.Add(hard);
using(var process=Process.Start(ln)!) {await process.WaitForExitAsync();if(process.ExitCode!=0)throw new Exception("hardlink fixture failed");}
await Refused(()=>service.InspectAsync(hard,1,default));
string changed=Path.Combine(media,"changed.mp4");await File.WriteAllTextAsync(changed,"old");
var identity=await service.InspectAsync(changed,1,default);
await File.WriteAllTextAsync(changed,"replacement-with-different-identity");
await Refused(()=>service.DeleteAsync(changed,identity.Ticket,2,1,default));
string again=Path.Combine(media,"again.mp4");await File.WriteAllTextAsync(again,"old");
var original=await service.InspectAsync(again,1,default);
await service.DeleteAsync(again,original.Ticket,3,1,default);
await File.WriteAllTextAsync(again,"new file");
await Refused(()=>service.DeleteAsync(again,original.Ticket,3,1,default));
string denied=Path.Combine(media,"denied.mp4");await File.WriteAllTextAsync(denied,"preserve");
var before=await service.InspectAsync(denied,1,default);
File.SetUnixFileMode(media,UnixFileMode.UserRead|UnixFileMode.UserExecute);
try { await Refused(()=>service.DeleteAsync(denied,before.Ticket,4,1,default)); }
finally {File.SetUnixFileMode(media,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);}
if(!File.Exists(outside)||!File.Exists(denied)||!File.Exists(again)||!File.Exists(changed)) throw new Exception("Protected file was lost");
Console.WriteLine($"PASS {checks} direct Server checks: single/multi-video, image/NFO, retry, boundary, traversal, symlink, hardlink, changed identity, recreated path, permission denial.");
Console.WriteLine("Isolated evidence retained: "+root);
