using AlphaProject;
using System.Reflection;
using System.IO;

var flags = BindingFlags.Instance | BindingFlags.NonPublic;
var inventory = Object.FindAnyObjectByType<PrototypeInventory>();
var building = Object.FindAnyObjectByType<BasicBuildingMode>();
if (inventory == null || building == null) throw new Exception("Player components missing");
var parts = (GameObject[])typeof(BasicBuildingMode).GetField("parts", flags).GetValue(building);
var sources = new List<GameObject>();
var names = new List<string>();
var materials = new List<Material>();
var supply = (Material)typeof(PrototypeInventory).GetField("supplyPickupMaterial", flags).GetValue(inventory);
foreach (PrototypeInventory.ItemType item in Enum.GetValues(typeof(PrototypeInventory.ItemType)))
{
    var source = (GameObject)typeof(PrototypeInventory).GetMethod("GetItemVisual", flags).Invoke(inventory, new object[] { item });
    if (item == PrototypeInventory.ItemType.Pistol || item == PrototypeInventory.ItemType.M4)
        source = inventory.GetComponent<PrototypeWeapon>().GetInventoryPreviewModel(item);
    if (item == PrototypeInventory.ItemType.Ration)
        source = Resources.Load<GameObject>("RationInventoryPreview");
    if (source == null) throw new Exception("Missing model: " + item);
    sources.Add(source);
    names.Add(item.ToString());
    materials.Add(item == PrototypeInventory.ItemType.Medkit || item == PrototypeInventory.ItemType.Bandage ||
        item == PrototypeInventory.ItemType.Scrap || item == PrototypeInventory.ItemType.Wood ? supply : null);
}
GameObject garage = null;
foreach (var part in parts)
{
    if (part == null || part.name == "Garage Door Right" || part.name == "Garage Door Frame" ||
        part.name == "Garage Door Panel" || part.name == "Sliding Door") continue;
    var source = part;
    if (part.name == "Garage Door Left")
    {
        garage = (GameObject)typeof(BasicBuildingMode).GetMethod("CreateGarageAssembly", flags).Invoke(building, null);
        garage.SetActive(false);
        source = garage;
    }
    sources.Add(source);
    names.Add(part.name);
    materials.Add(null);
}
var report = new List<string>();
var atlas = new Texture2D(8 * 256, ((sources.Count + 7) / 8) * 256, TextureFormat.RGB24, false);
var previous = RenderTexture.active;
using (var cache = new ModelPreviewCache())
{
    try
    {
        for (int i = 0; i < sources.Count; i++) cache.Get(i, sources[i], materials[i]);
        for (int i = 0; i < sources.Count; i += 2) cache.RenderPending();
        for (int i = 0; i < sources.Count; i++)
        {
            var texture = (RenderTexture)cache.Get(i, sources[i], materials[i]);
            if (texture == null || !texture.IsCreated()) throw new Exception("Missing texture: " + names[i]);
            if (cache.Get(i, sources[i], materials[i]) != texture) throw new Exception("Cache not reused");
            RenderTexture.active = texture;
            var pixels = new Texture2D(256, 256, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
            pixels.Apply();
            var colors = pixels.GetPixels32();
            var background = colors[0];
            int foreground = 0, magenta = 0;
            foreach (var color in colors)
            {
                if (Math.Abs(color.r - background.r) + Math.Abs(color.g - background.g) + Math.Abs(color.b - background.b) > 35) foreground++;
                if (color.r > 220 && color.b > 220 && color.g < 40) magenta++;
            }
            atlas.SetPixels32((i % 8) * 256, atlas.height - (i / 8 + 1) * 256, 256, 256, colors);
            Object.DestroyImmediate(pixels);
            report.Add(i + ": " + names[i] + " foreground=" + foreground + " magenta=" + magenta);
            if (foreground < 100 || magenta > 50) throw new Exception("Invalid render: " + report[report.Count - 1]);
        }
        atlas.Apply();
        File.WriteAllBytes("Verification/ModelPreviewAtlas.png", atlas.EncodeToPNG());
        report.Add("PASS: " + sources.Count + " models rendered; nonblank, no missing shaders, cache reused.");
        File.WriteAllLines("Verification/ModelPreviewValidation.txt", report);
    }
    finally
    {
        RenderTexture.active = previous;
        Object.DestroyImmediate(atlas);
        if (garage != null) Object.DestroyImmediate(garage);
    }
}
return report.Last();
