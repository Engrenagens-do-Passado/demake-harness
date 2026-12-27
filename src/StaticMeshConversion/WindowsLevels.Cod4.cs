using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace helengine.demake.windows;

public sealed partial class WindowsLibrary
{
    // Offsets are valid only for the SHA-256 pinned decompressed zone of this DVD revision.
    readonly record struct Cod4Zone(string File,int Size,string Digest,int World,int Vertices,int Indices,
        int Surfaces,int MaterialBase,int MaterialCount,int SurfaceCount);

    static readonly Dictionary<string,Cod4Zone> Cod4Zones=new(StringComparer.Ordinal)
    {
        ["cod4"]=new("mp_crash.ff",63106933,
            "8F6163C80C66967D703C5C1AD1930233833E1481DABCCA2967235F81F588F0C6",
            0xf0da80,0x1aa77bb,0xf0dd35,0x220620d,0x4085c7c9,134,5558),
        ["cod4-fng"]=new("killhouse.ff",135666232,
            "13869EA2FB2F2F675474FF24AF69A4CEEEB4A7625C7CA812A89C7135B81FCFF2",
            0x2272576,0x3d67dc6,0x227282c,0x50e21ee,0x40edca4d,170,8694),
        ["cod4-cargoship"]=new("cargoship.ff",148871473,
            "0CE45A5D51CBB885FB40E2793C057272E4B701D3409FE0DC952516E21946DDB8",
            0x13e4d9e,0x2d547d0,0x13e5054,0x4369c77,0x40dc9ce5,162,14563),
        ["cod4-coup"]=new("coup.ff",152490155,
            "0FD481D15880DA1B7A7208F7E5CC932B49DD3A7675B882D0296F5D7A3DD67F63",
            0x1baa387,0x39c6810,0x1baa638,0x4eefa6c,0x40fdf229,226,17494),
        ["cod4-blackout"]=new("blackout.ff",139703967,
            "E480CE0ED966058BF33F542384AC53B8A5D2B961F771DDADF657E77319AADF60",
            0x1fe8e16,0x37a590c,0x1fe90cb,0x46ca0c7,0x40fd4a5d,197,8951),
        ["cod4-armada"]=new("armada.ff",161782187,
            "E582D65C5D3C34AE736962AD47F2B1023696AC73DE45236D637556EFBE3912F5",
            0x24825f3,0x3fe4f0e,0x24828a6,0x547bde8,0x4137edc9,255,16522),
        ["cod4-bog_a"]=new("bog_a.ff",134644561,
            "3C9A89F81DFF8A8F9EA6CCB56BC67FF73663A6F370F0223C696C7345EEB4BF0C",
            0x1db1321,0x3811bbd,0x1db15d3,0x45c3a22,0x41241e9d,208,11157),
        ["cod4-hunted"]=new("hunted.ff",142440087,
            "C213ACF4F2616824AB556125EF9C47B3152FF292239E56A4ABCA6A774CCC050E",
            0x1d61db2,0x3497fbe,0x1d62065,0x45bba21,0x40e64881,203,11441),
        ["cod4-ac130"]=new("ac130.ff",87406178,
            "D290CD5A81E9BC2DD895501565DC73424601C09760277F9630651C65AED5A7DA",
            0x8a841b,0xe098f3,0x8a86cd,0x20a6b42,0x4059e291,85,8583),
    };

    void Cod4Level(string media,Cod4Zone zone)
    {
        string path=Path.Combine(media,zone.File);
        Source(path);
        using var input=File.OpenRead(path);
        byte[] header=new byte[12];
        input.ReadExactly(header);
        Check(header.AsSpan(0,8).SequenceEqual("IWffu100"u8)&&I(header,8)==5,"Expected IWffu100 v5");
        using var compressed=new ZLibStream(input,CompressionMode.Decompress);
        byte[] b=new byte[zone.Size];
        compressed.ReadExactly(b);
        Check(compressed.ReadByte()==-1 && Convert.ToHexString(SHA256.HashData(b))==zone.Digest,
            $"Unverified {zone.File} layout");
        int world=zone.World,vertices=zone.Vertices,indices=zone.Indices,surfaces=zone.Surfaces;
        int nv=I(b,world),ni=I(b,world-32),ns=I(b,world-24);
        var materials=new List<Batch>();
        var sharedImages=new List<(int reference,Batch batch)>();
        var area=Encoding.Latin1.GetString(b,world,vertices-world);
        foreach(Match match in Regex.Matches(area,@"wc/[\w~./-]+\x00",RegexOptions.CultureInvariant))
        {
            int pos=world+match.Index;
            var batch=Material(match.Value[..^1]);
            materials.Add(batch);
            // A campaign material may reuse a prior image in the same zone. For example,
            // on the ship, dry and wet paint share a color map despite distinct specular maps.
            if(zone.File!="mp_crash.ff")
            {
                int table=pos+match.Length;
                for(int j=0;j<b[pos-22];j++)
                {
                    int at=table+12*j;
                    if(b[at+4]=='c' && b[at+5]=='p' && I(b,at+8)>0)
                        sharedImages.Add((I(b,at+8),batch));
                }
            }
            batch.image=ColorMap(pos);
            if(batch.image!=null)continue;
            // The zone can refer to a previously emitted image. Record same-name model
            // materials as hypotheses, separate from directly resolved inline images.
            string model="mc/"+match.Value[3..^1];
            int candidate=b.AsSpan(0,world).IndexOf(Encoding.Latin1.GetBytes(model+"\0"));
            if(candidate>=80 && ColorMap(candidate) is string key)
            {
                batch.image=key;
                batch.inferredFrom=model;
            }
        }
        // Keep the model-based inference visible in the manifest. A shared reference
        // alone cannot recover an image name if the candidates are absent or disagree.
        foreach(var group in sharedImages.GroupBy(x=>x.reference))
        {
            var names=group.Select(x=>x.batch.image).OfType<string>().Distinct().ToArray();
            if(names.Length!=1)continue;
            var source=group.First(x=>x.batch.image==names[0]).batch;
            foreach(var (_,batch) in group)
            {
                if(batch.image!=null)continue;
                batch.image=source.image;
                batch.inferredFrom=source.inferredFrom;
            }
        }
        string? ColorMap(int pos)
        {
            int slots=b[pos-22],table=pos;
            ReadName(b,ref table);
            int data=table+12*slots;
            for(int j=0;j<slots;j++)
            {
                int at=table+12*j;
                if(I(b,at+8)!=-1)continue;
                if(I(b,data+32)!=-1)break;
                int storage=I(b,data+4);
                data+=36;
                string key=ReadName(b,ref data);
                if(b[at+4]=='c' && b[at+5]=='p')return key.TrimStart(',');
                if(storage==-2)data+=16;
                else if(storage!=0)break;
            }
            return null;
        }
        Check(materials.Count==zone.MaterialCount && ns==zone.SurfaceCount,"Unexpected CoD4 materials or surfaces");
        for(int j=0;j<ns;j++)
        {
            int a=surfaces+48*j,delta=I(b,a+16)-zone.MaterialBase;
            Check(delta>=0 && delta%8==0 && delta/8<materials.Count,"Material reference");
            DrawRange(materials[delta/8],b,vertices,nv,indices,ni,a,true);
        }
    }
}
