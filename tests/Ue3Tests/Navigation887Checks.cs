using helengine.demake.unreal3;

internal static partial class Program
{
    static void Navigation887Checks()
    {
        // A two-triangle square, with one shared edge. Serialized XYZ is Recast -X,Z,-Y.
        byte[] tile=new byte[96+4*12+2*32+2*12+2*8+2*4+4*16];
        void Put(int at,int n)=>BitConverter.GetBytes(n).CopyTo(tile,at);
        void Word(int at,int n)=>BitConverter.GetBytes((ushort)n).CopyTo(tile,at);
        void Float(int at,float x)=>Put(at,BitConverter.SingleToInt32Bits(x));
        Put(0,0x444e4156);Put(4,4);Put(20,2);Put(24,4);Put(28,2);Put(32,2);
        Put(40,2);Put(44,4);Put(52,2);Float(92,1);
        Float(108,-1);Float(124,-1);Float(128,-1);Float(132,-1);Float(140,-1);
        void Triangle(int at,int a,int b,int c,int next) {
            Word(at+4,a);Word(at+6,b);Word(at+8,c);Word(at+16,next);Word(at+28,1);
            tile[at+30]=3;tile[at+31]=63;
        }
        Triangle(144,1,2,0,2);Triangle(176,2,1,3,1);
        var map=RecastTile887.Decode(tile);
        Require(map.Points[2]==new System.Numerics.Vector3(0,1,-1)&&map.Polygons.Length==2&&
            map.Polygons[0].Neighbors.SequenceEqual([1,-1,-1]),"Recast 887 source axes and neighbors");
        foreach(var (index,value) in new[]{(4,3),(24,255),(148,4),(160,3),(174,7),(192,0),(206,0)}) {
            var bad=(byte[])tile.Clone();
            bad[index]=(byte)value;
            bool ok=false;
            try{_=RecastTile887.Decode(bad);}catch(InvalidDataException){ok=true;}
            Require(ok,"Invalid Recast 887 field "+index);
        }
    }
}
