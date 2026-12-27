namespace helengine.demake.unreal3;

/// <summary>UE3 export references and evidence. A bank export ID does not identify an HIRC event or a WEM.</summary>
public sealed record MatineeAkKey(int EventId,int KeyPropertiesId)
{
    public int? RequiredBankId { get; init; }
    public string? EventPath { get; init; }
    public string? BankPath { get; init; }
    public string? EventSha256 { get; init; }
    public string? PropertiesSha256 { get; init; }
    public string? BankSha256 { get; init; }

    internal MatineeAkKey Resolve(PropertyPackage package,int trackId,int taggedOffset)
    {
        var exports=package.Table.Exports;
        void Expect(int id,string kind)
        {
            if(id<1 || id>exports.Length || exports[id-1].Kind!=kind)
                throw new InvalidDataException("Unresolved "+kind+" export "+id);
        }
        Expect(EventId,"AkEvent");
        Expect(KeyPropertiesId,"InterpTrackAkEventKeyProperties");
        if(exports[KeyPropertiesId-1].Parent!=trackId)
            throw new InvalidDataException("Ak event key properties belong to another track.");
        var fields=package.ReadTagged(EventId,taggedOffset);
        var banks=fields.Items.Where(t=>t.Name.Text=="RequiredBank").ToArray();
        if(banks.Length!=1 || banks[0].Name.Number!=0 || banks[0].ArrayIndex!=0 ||
           banks[0].Type.Text!="ObjectProperty" || banks[0].Value is not NativeObjectReference bank)
            throw new InvalidDataException("Unresolved or ambiguous RequiredBank.");
        Expect(bank.Index,"AkBank");
        return this with {
            RequiredBankId=bank.Index,EventPath=package.Table.ObjectPath(EventId),
            BankPath=package.Table.ObjectPath(bank.Index),EventSha256=exports[EventId-1].Sha256,
            PropertiesSha256=exports[KeyPropertiesId-1].Sha256,BankSha256=exports[bank.Index-1].Sha256
        };
    }
}
