using helengine.demake.unreal3;

internal static partial class Program {
    static void CheckLanguageContainer() {
        PackageTable.Import[] imports=[new(-1,"Package","Speech",0,"Core"),new(-2,"SoundNodeWave","Spoken",-1,"Engine")];
        PackageTable.Import[] kinds=[new(-1,"Package","Engine",0,"Core"),new(-2,"Class","SoundNodeWave",-1,"Core")];
        var container=new PackageTable.Export(1,"Package","Speech",0,0,0,0,0,0,0,"a");
        var wave=new PackageTable.Export(2,"SoundNodeWave","Spoken",1,-2,0,0,0,0,0,"b");
        var from=new PackageTable("Level.upk","a",0,"a",imports,[]);
        var to=new PackageTable("Level_LOC_INT.upk","b",0,"b",kinds,[container,wave]);
        int? Pick(PackageTable dest)=>LocalizedSound.Find(from,dest,"INT",-2);
        Require(Pick(to)==2,"Localized export via exact class and virtual package");
        Require(Pick(to with{Exports=[container with{Name="Other"},wave]})==null,"No search by leaf");
        Require(Pick(to with{Exports=[container,wave with{Class=-1}]})==null,"No mismatched class");
        Require(Pick(to with{Exports=[container with{Kind="Other"},wave]})==null,"No mismatched container");
        Reject(()=>Pick(to with{Exports=[container,wave,wave with{Id=3}]}),"Ambiguous localized identity");
        Reject(()=>Pick(to with{File="Level_LOC_FRA.upk"}),"Incorrect language");
        Reject(()=>LocalizedSound.Find(from,to,"int",-2),"Unverified culture fallback");
        Reject(()=>LocalizedSound.Find(from,to,"INT",1),"Non-import reference");
    }
}
