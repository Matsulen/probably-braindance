using System.Buffers.Binary;
using System.Text.Json;
using BraindanceExpansion;

int passes = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
    passes++;
}

static string Art(Tape tape, bool full = true) => SpriteKeys.Tape(tape.Role, full, tape.Content);
static RecordingContent Recording(string primary, string extra = "", bool black = false) =>
    RecordingContent.Read(primary, extra, RecordingContent.Noise, EditKind.None, black, false,
        250, black ? 3 : 0) ?? throw new InvalidOperationException("Invalid test input.");

var families = new Dictionary<string, string[]>
{
    ["life"] = new[] { "sex", "luxury-life", "real-meat-feast", "barefoot-snow", "vacation", "romance" },
    ["social"] = new[] { "arena-headliner", "star-date", "sky-banquet", "dynasty-wedding" },
    ["action"] = new[] { "extreme-sports", "racing", "combat-sports", "diving", "whale-swim", "space-exploration", "space-racing" },
    ["tech"] = new[] { "spaceship-piloting", "orbital-drop", "cyberflight", "dual-body" },
    ["dream"] = new[] { "lucid-dream" },
};
var expected = families.SelectMany(f => f.Value.Select(id => (Id: id, Group: f.Key)))
    .ToDictionary(x => x.Id, x => x.Group, StringComparer.Ordinal);

using var catalog = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "confirmed-primary-themes.json")));
var rows = catalog.RootElement.GetProperty("primaryThemes").EnumerateArray().ToArray();
var liveOrdinaryIds = rows.Where(r => r.GetProperty("edition").GetString() == "ordinary")
    .Select(r => r.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
Check(liveOrdinaryIds.Count == 22 && liveOrdinaryIds.SetEquals(expected.Keys),
    "art family coverage must match all 22 confirmed ordinary themes exactly");
foreach (var entry in catalog.RootElement.GetProperty("streetThemes").EnumerateArray())
{
    var id=entry.GetProperty("id").GetString()!;
    var raw=Tape.Raw(Guid.NewGuid(),3,Recording(id));
    var disc=Tape.Edit(raw,EditKind.RoughCut,Guid.NewGuid())!;
    Check(!liveOrdinaryIds.Contains(id) && Art(raw)=="chip-b-raw-master" &&
        Art(Tape.Read(disc.Encode())!).StartsWith("chip-b-theme-"), id+": commissioned master and finished disc art");
}

foreach (var (topic, family) in expected)
{
    string key = "chip-b-theme-" + family;
    var raw = Tape.Raw(Guid.NewGuid(), 3, Recording(topic));
    var supplied = Tape.FromRecordedSupplier(raw, Guid.NewGuid())!;
    var roughCut = Tape.Edit(raw, EditKind.RoughCut, Guid.NewGuid())!;
    Check(Art(roughCut) == key, topic + ": rough cut switches the master to its finished artwork");
    var edited = Tape.Edit(roughCut, EditKind.Denoise, Guid.NewGuid())!;
    var blank = Tape.Blank(Guid.NewGuid());
    var job = CopyJob.Start(Guid.NewGuid(), edited, blank)!;
    var copy = Tape.Finish(job, edited, blank)!;
    Check(Art(raw) == "chip-b-raw-master", topic + ": native raw shows artwork #2");
    Check(Art(supplied) == key, topic + ": supplier finished");
    Check(Art(edited) == key, topic + ": edited finished");
    Check(Art(copy) == key && copy.Instance == blank.Instance, topic + ": finished copy colors by source theme, not carrier");
    Check(Art(Tape.Read(copy.Encode())!) == key, topic + ": no new serialized field required");
}
Check(Art(Tape.Blank(Guid.NewGuid())) == "chip-b-gray-blank", "native empty uses accepted gray B");
static Tape Finished(RecordingContent content) => Tape.FromRecordedSupplier(Tape.Raw(Guid.NewGuid(), 2, content), Guid.NewGuid())!;
Check(Art(Finished(RecordingContent.OrdinarySupplierRaw)) == "chip-b",
    "old theme-less finished ordinary uses #4 fallback");
Check(Art(Finished(RecordingContent.OrdinarySupplierRaw)) == "chip-b", "unthemed stock falls back");
Check(Art(Finished(Recording("brand-new-theme", "food"))) == "chip-b",
    "an extra theme does not color an unknown primary");
Check(Art(Finished(Recording("medical", "romance"))) == "chip-b-theme-tech",
    "when known, the primary theme still wins over extra themes");
foreach (var archived in catalog.RootElement.GetProperty("legacyPrimaryThemes").EnumerateArray())
{
    if (archived.GetProperty("edition").GetString() != "ordinary") continue;
    string id = archived.GetProperty("id").GetString()!;
    Check(!liveOrdinaryIds.Contains(id) && Art(Finished(Recording(id))).StartsWith("chip-b-theme-"),
        id + ": retired ordinary discs keep their artwork");
}
Check(SpriteKeys.Tape(TapeRole.Finished, true) == "chip-b", "missing content falls back without guessing");

var rawBlack = Tape.Raw(Guid.NewGuid(), 2, Recording("food", black: true));
var readyBlack = Tape.FromRecordedSupplier(rawBlack, Guid.NewGuid())!;
var censored = Tape.Edit(readyBlack, EditKind.Mosaic, Guid.NewGuid())!;
Check(Art(rawBlack) == "chip-b-raw-master" && Art(readyBlack) == "chip-b-black-red",
    "black theme uses #2 while raw, and #5 once finished regardless of conflicting theme key");
Check(censored.Content.IsBlack && !censored.Content.IsEffectivelyContraband && Art(censored) == "chip-b-black-red",
    "black still looks black after its contraband rating is cleared by mosaic");
var blackBlank = Tape.Blank(Guid.NewGuid());
var blackJob = CopyJob.Start(Guid.NewGuid(), censored, blackBlank)!;
var blackCopy = Tape.Finish(blackJob, censored, blackBlank)!;
Check(Art(Tape.Read(blackCopy.Encode())!) == "chip-b-black-red", "censored black copy stays black after saving/loading");
Check(Art(Finished(RecordingContent.BlackSupplierRaw)) == "chip-b-black-red",
    "theme-less black still looks black");

foreach (var row in rows.Where(r => r.GetProperty("edition").GetString() == "black"))
{
    var id = row.GetProperty("id").GetString()!;
    Check(Art(Finished(Recording(id, black: true))) == "chip-b-black-red",
        "confirmed black: " + id);
}
var ordinaryCensored = Tape.Edit(Tape.FromRecordedSupplier(Tape.Raw(Guid.NewGuid(), 2, Recording("dream")), Guid.NewGuid()),
    EditKind.Mosaic, Guid.NewGuid())!;
Check(Art(ordinaryCensored) == "chip-b-theme-dream", "mosaic alone does not classify an ordinary chip as black");
Check(Art(rawBlack, false) == "legacy-master", "legacy raw retains correct shape-specific fallback even if black");
Check(Art(Tape.Blank(Guid.NewGuid()), false) == "legacy-carrier", "legacy empty keeps legacy carrier");
Check(Art(blackCopy, false) == "legacy-finished-placeholder", "legacy finished keeps prior art even if black");
Check(Art(ordinaryCensored, false) == "legacy-finished-placeholder", "legacy themed finished also keeps prior art");
Check(SpriteKeys.TapeWidth == 2 && SpriteKeys.TapeHeight == 1, "native tape inventory shape is horizontal 2x1");

foreach (var tape in expected.Keys.Select(t => Finished(Recording(t)))
    .Concat(new[] { Tape.Blank(Guid.NewGuid()), rawBlack, readyBlack, censored, Finished(RecordingContent.OrdinarySupplierRaw) }))
{
    string originalVerticalKey = Art(tape);
    Check(SpriteKeys.TapeForFootprint(tape.Role, horizontal: true, vertical: false, content: tape.Content) ==
        originalVerticalKey + "-horizontal", "horizontal base routes to new artwork");
    Check(SpriteKeys.TapeForFootprint(tape.Role, horizontal: false, vertical: true, content: tape.Content) ==
        originalVerticalKey, "vertical base retains its v0.10.24 reserved art");
    Check(SpriteKeys.TapeForFootprint(tape.Role, horizontal: false, vertical: false, content: tape.Content) ==
        Art(tape, false), "smaller older-than-v0.10.24 items keep their original art fallback");
}

var native = families.Keys.Select(f => "chip-b-theme-" + f)
    .Concat(new[] { "chip-b", "chip-b-gray-blank", "chip-b-black-red", "chip-b-raw-master" });
foreach (var key in native.Select(key => key + "-horizontal"))
{
    var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Items", key + ".png"));
    Check(bytes.Length >= 24
        && BinaryPrimitives.ReadUInt64BigEndian(bytes) == 0x89504E470D0A1A0AUL,
        key + ": actual PNG present");
    int width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
    int height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
    bool horizontal = key.EndsWith("-horizontal", StringComparison.Ordinal);
    Check(width == (horizontal ? 32 : 16) && height == (horizontal || key.StartsWith("legacy-", StringComparison.Ordinal) ? 16 : 32),
        key + ": proper native resolution");
}

Console.WriteLine($"{passes} tape art assertions passed");
