using System.Globalization;
namespace helengine.demake.unreal3.Harness;

internal static class SoundGraphQuery
{
    internal static int Run(Options options)
    {
        int Number(string key,int minimum)=>int.TryParse(options.Need(key),NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&n>=minimum?n:throw new ArgumentException("Invalid "+key);
        string root=Path.GetFullPath(options.Need("--raiz"));var files=PackageFiles.List(root,options.Need("--arquivo"));if(files is not[var file])throw new ArgumentException("Select exactly one package.");
        int start=Number("--inicio",0),nodeStart=Number("--inicio-no",0);int? requested=options.Get("--id") is null?null:Number("--id",1);
        var original=PackageFiles.Read(Path.Combine(root,file));var package=new PropertyPackage(file,Inspect.Package(options,file,original));
        var dependencies=options.Get("--externos") is string mask?PackageFiles.List(root,mask).Select(path=>new PropertyPackage(path,Inspect.Package(options,path,PackageFiles.Read(Path.Combine(root,path))))).ToArray():[];
        ResolvedSoundGraphObject Resolve(SoundGraphImport import){
            var matches=dependencies.SelectMany(p=>p.Table.Exports.Where(e=>e.Kind==import.Kind&&p.Table.ObjectPath(e.Id)==import.Path).Select(e=>new ResolvedSoundGraphObject(p,e.Id,nodeStart))).ToArray();
            if(matches.Length>1)throw new InvalidDataException("Ambiguous external sound/class object "+import.Path);return matches.SingleOrDefault();
        }
        using var result=new Results(options,"somgrafo");int examined=0;
        foreach(var export in package.Table.Exports.Where(e=>requested.HasValue?e.Id==requested:Options.Matches(options.Get("--classe")??"SoundCue",e.Kind)&&Options.Matches(options.Get("--nome"),e.Name))){
            examined++;
            try{
                var graph=new SoundGraphReader(package,Resolve).Read(export.Id,start,nodeStart,ObjectReferenceArrayInterpretation.ConfirmedObjectReferences);
                result.Hit(new{package=file,sourceSha256=PackageTable.Hash(original),graph},$"{file} #{export.Id} {export.Kind} nodes={graph.Nodes.Length} links={graph.Links.Length} complete={graph.Complete} defaults=0 playback=0");
                foreach(var diagnostic in graph.Diagnostics)result.Failed($"#{diagnostic.Address.ExportId} {diagnostic.Code}: {diagnostic.Message}");
            }catch(Exception error)when(error is InvalidDataException or IOException or OverflowException){result.Failed($"{file} #{export.Id}: {error.Message}");}
        }
        if(requested.HasValue&&examined==0)throw new ArgumentException("Export ID out of range.");return result.Complete(examined,root);
    }
}
