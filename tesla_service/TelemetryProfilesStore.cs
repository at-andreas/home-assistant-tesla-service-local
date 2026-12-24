public sealed record ProfileRequest(string Model,string Name,Dictionary<string,int>? Fields);

public sealed class TelemetryProfilesStore {
    private const string CatalogueKey="profiles:catalogue:v1";
    private readonly SecureStore store;
    private readonly bool location;
    private readonly object gate=new();
    public sealed record Catalogue(Dictionary<string,string[]> Models,
        Dictionary<string,Dictionary<string,int>> Packages);
    public Catalogue Available { get; }

    public TelemetryProfilesStore(SecureStore store,TeslaOptions options) {
        this.store=store;
        location=options.LocationEnabled;
        var data=store.Get<Catalogue>(CatalogueKey);
        if(data==null) {
            data=Seed();
            store.Put(CatalogueKey,data);
        }
        foreach(var package in data.Packages.Values) {
            if(!location)foreach(var key in package.Keys.Where(VehicleFields.IsLocationField).ToArray())
                package.Remove(key);
        }
        Available=data;
    }

    private static Catalogue Seed() {
        var packages=EmbeddedAssets.ReadJson<Dictionary<string,Dictionary<string,int>>>("model-y.json");
        var common=packages.Keys.ToArray();
        var extra=TelemetryCatalog.Fields.Select(x=>x.Name)
            .Except(packages.Values.SelectMany(x=>x.Keys)).Where(k=>k!="RouteLastUpdated").ToArray();
        packages["semi"]=extra.Where(x=>x.StartsWith("Semi",StringComparison.Ordinal)).ToDictionary(x=>x,_=>300);
        packages["tri"]=extra.Where(x=>x.EndsWith("REL",StringComparison.Ordinal) ||
            x.EndsWith("RER",StringComparison.Ordinal)).ToDictionary(x=>x,_=>300);
        packages["truck"]=extra.Except(packages["semi"].Keys).Except(packages["tri"].Keys).ToDictionary(x=>x,_=>300);
        return new(new() {
            ["Model Y"]=common, ["Model 3"]=common,
            ["Model S"]=[..common,"tri"], ["Model X"]=[..common,"tri"],
            ["Cybertruck"]=[..common,"tri","truck"], ["Semi"]=[..common,"semi"]
        },packages);
    }

    private Dictionary<string,Dictionary<string,int>> Read(string model) =>
        store.Get<Dictionary<string,Dictionary<string,int>>>("profiles:user:"+model) ?? new();

    public Dictionary<string,Dictionary<string,int>> Saved(string model) {
        lock(gate) {
            if(!Available.Models.ContainsKey(model))throw new ServiceError(L10n.Get("pkg_invalid"));
            var saved=Read(model);
            if(!location)foreach(var fields in saved.Values)
                foreach(var name in fields.Keys.Where(VehicleFields.IsLocationField).ToArray())fields.Remove(name);
            return saved;
        }
    }

    public void Change(ProfileRequest request,bool delete) {
        lock(gate) {
            var name=request.Name?.Trim();
            if(request.Model==null || !Available.Models.ContainsKey(request.Model) ||
                string.IsNullOrEmpty(name) || name.Length>60 || name.Any(char.IsControl))
                throw new ServiceError(L10n.Get("pkg_invalid"));
            var saved=Read(request.Model);
            if(delete) {
                if(!saved.Remove(name))throw new ServiceError(L10n.Get("pkg_invalid"));
            } else {
                if(request.Fields==null)throw new ServiceError(L10n.Get("telemetry_fields_invalid"));
                TelemetryCatalog.Validate(request.Fields,location);
                if(!saved.TryAdd(name,request.Fields))throw new ServiceError(L10n.Get("pkg_invalid"));
            }
            store.Put("profiles:user:"+request.Model,saved);
        }
    }
}
