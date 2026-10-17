// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Runtime.Loader;
var dir=@"C:\Program Files (x86)\Steam\steamapps\common\tModLoader";
AssemblyLoadContext.Default.Resolving+=(c,n)=>{var f=Directory.EnumerateFiles(dir,n.Name+".dll",SearchOption.AllDirectories).Where(f=>!f.Contains("/ref/")&&!f.Contains("\\ref\\")).FirstOrDefault();return f==null?null:c.LoadFromAssemblyPath(f);};
var tml=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir,"tModLoader.dll"));
var boot=tml.GetType("Terraria.Program");var save=Path.Combine(AppContext.BaseDirectory,"private-save");Directory.CreateDirectory(save);foreach(var n in new[]{"SavePath","<SavePathShared>k__BackingField"})boot.GetField(n,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static)?.SetValue(null,save);

try { typeof(Runner).GetMethod("Run").Invoke(null,new object[]{args}); } catch(Exception e){Console.WriteLine("BLOCKER "+e);Environment.ExitCode=1;}
