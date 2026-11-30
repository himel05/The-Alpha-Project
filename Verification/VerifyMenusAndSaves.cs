using AlphaProject;
using System.IO;
using System.Reflection;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

var report = new List<string>();
void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL: " + message);
    report.Add("PASS: " + message);
    File.WriteAllLines("Verification/MenuSaveValidation.txt", report);
}
var flags = BindingFlags.NonPublic | BindingFlags.Instance;
GameSaveStore.EditorSavePathOverride = Path.GetFullPath("Verification/TestSaves/survival.json");
var menu = GameMenu.Instance;
Check(menu != null && menu.CurrentScreen == GameMenu.ScreenState.Main, "Boot opens the main menu");
Check(Time.timeScale == 0 && GameMenu.IsBlockingGameplay, "Main menu freezes gameplay");
var preview = GameObject.Find("Hound Preview Geometry");
Check(preview != null && preview.GetComponentsInChildren<MonoBehaviour>(true).Length == 0,
    "Hound preview contains geometry only, with no gameplay scripts");
menu.StartNewGame();
await Wait.Until(() => GameMenu.Instance != null && GameMenu.Instance != menu && GameMenu.Instance.HasSession, timeoutMs: 60000);
menu = GameMenu.Instance;
Check(menu.CurrentScreen == GameMenu.ScreenState.Playing, "New game reloads into gameplay");
await Task.Delay(300);
var keyboard = Keyboard.current;
InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
await Wait.Until(() => menu.CurrentScreen == GameMenu.ScreenState.Pause, timeoutMs: 5000);
InputSystem.QueueStateEvent(keyboard, new KeyboardState());
Check(Time.timeScale == 0 && AudioListener.pause, "ESC opens pause and stops time/audio");
var player = Object.FindAnyObjectByType<FirstPersonController>();
var hound = Object.FindAnyObjectByType<HoundV3Customization>();
var inventory = player.GetComponent<PrototypeInventory>();
var weapon = player.GetComponent<PrototypeWeapon>();
var building = player.GetComponent<BasicBuildingMode>();
Vector3 pausedPosition = player.transform.position;
InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.F, Key.B, Key.I));
await Task.Delay(350);
InputSystem.QueueStateEvent(keyboard, new KeyboardState());
Check(player.transform.position == pausedPosition && !player.IsInVehicle && !building.IsActive && !inventory.IsOpen,
    "Paused input cannot move, enter vehicle, build, or open inventory");

hound.SetWindowArmor(true);
hound.SetFrontGrillArmor(true);
hound.SetBasicGrill(true);
hound.SetBasicFrontBumper(true);
hound.SetBasicBackBumper(true);
hound.SetBullBar(true);
hound.SetLooptopLight(true);
var inventoryState = inventory.CaptureState();
inventoryState.health = 63;
inventoryState.counts[(int)PrototypeInventory.ItemType.Scrap] = 27;
inventory.RestoreState(inventoryState);
var weaponState = weapon.CaptureState();
for (int i = 0; i < weaponState.owned.Length; i++) { weaponState.owned[i] = true; weaponState.rounds[i] = 3 + i; }
weaponState.activeSlot = 0;
weapon.RestoreState(weaponState);

GameObject[] prefabs = (GameObject[])typeof(BasicBuildingMode).GetField("parts", flags).GetValue(building);
var foundationPrefab = prefabs.First(p => p != null && p.name == "Basic Base");
var foundation = building.RestoreBuilding(foundationPrefab.name, BuildingPartKind.Foundation,
    player.transform.position + Vector3.right * 8, Quaternion.identity, Vector3.one);
foundation.Initialize(BuildingPartKind.Foundation, null, -1, new Vector2(4, 4), false);
var wallPrefab = prefabs.First(p => p != null && p.name == "Basic Wall");
var wall = building.RestoreBuilding(wallPrefab.name, BuildingPartKind.Wall,
    foundation.transform.position + Vector3.up * 2, Quaternion.identity, Vector3.one);
wall.Initialize(BuildingPartKind.Wall, foundation, 1, new Vector2(4, .2f), false);
string removedWeaponName = Object.FindObjectsByType<WeaponPickup>().First().name;
Object.FindObjectsByType<WeaponPickup>().First().Collect();
var pickup = Object.FindObjectsByType<InventoryPickup>().First(p => p.Quantity > 0);
pickup.Collect(pickup.Quantity);
inventory.CreateSavedDrop(PrototypeInventory.ItemType.Wood, 4, player.transform.position + Vector3.forward * 3);
var enemy = Object.FindObjectsByType<HostileNpc>().First(n => !n.IsDead);
enemy.ApplyDamage(10000);
Check(Mathf.Abs(enemy.RespawnRemaining - 1800f) < .01f, "Enemy death starts a 30 minute respawn timer");
float remaining = enemy.RespawnRemaining;
await Task.Delay(200);
Check(Mathf.Abs(enemy.RespawnRemaining - remaining) < .01f, "Respawn timer does not advance while paused");
typeof(HostileNpc).GetField("respawnAt", flags).SetValue(enemy, Time.time + 901f);
await Task.Delay(150);
Check(menu.SaveGame(), "Manual save writes successfully");
Check(GameSaveStore.TryRead(out var saved, out var error), "Save JSON reads and validates");
Check(File.Exists(GameSaveStore.SavePath + ".bak"), "Replacing a save keeps an atomic backup");
int expectedBuildings = saved.world.buildings.Length;
int expectedWeapons = saved.world.remainingWeapons.Length;
int expectedPickups = saved.world.pickups.Length;
var expectedInventory = JsonUtility.ToJson(saved.inventory);
var expectedWeaponsState = JsonUtility.ToJson(saved.weapons);
var expectedVehicle = saved.vehiclePosition;
var expectedPlayer = saved.playerPosition;
var expectedCorpse = saved.world.enemies.First(n => n.dead);

menu.ReturnToMain();
Check(menu.CurrentScreen == GameMenu.ScreenState.Main, "Return to main saves and shows menu");
preview = GameObject.Find("Hound Preview Geometry");
var previewNames = preview.GetComponentsInChildren<Transform>().Select(t => t.name).ToArray();
Check(previewNames.Any(n => n.Contains("front window armor")) && previewNames.Any(n => n.Contains("front grill aromor")),
    "Main menu Hound shows equipped window and front armor");
menu.LoadGame();
await Wait.Until(() => GameMenu.Instance != null && GameMenu.Instance != menu && GameMenu.Instance.HasSession, timeoutMs: 60000);
menu = GameMenu.Instance;
menu.PauseGame();
var restored = menu.CaptureGame();
Check(restored.equipment.windowArmor && restored.equipment.frontArmor && restored.equipment.roofLight
    && restored.equipment.bullBar && restored.equipment.frontBumper && restored.equipment.backBumper && restored.equipment.basicGrill,
    "All seven Hound equipment flags restore after scene reload");
Check(Vector3.Distance(restored.playerPosition, expectedPlayer) < .15f
    && Vector3.Distance(restored.vehiclePosition, expectedVehicle) < .15f, "Player and vehicle positions restore");
Check(JsonUtility.ToJson(restored.inventory) == expectedInventory, "Health and every inventory count restore");
Check(JsonUtility.ToJson(restored.weapons) == expectedWeaponsState, "Weapon ownership, selection and magazine rounds restore");
Check(restored.world.buildings.Length == expectedBuildings, "Building count restores without duplication");
Check(restored.world.buildings.Any(b => b.kind == BuildingPartKind.Wall && b.support != null
    && restored.world.buildings.Any(f => f.id == b.support)), "Building support links restore");
Check(restored.world.remainingWeapons.Length == expectedWeapons && restored.world.pickups.Length == expectedPickups,
    "Collected pickups stay collected and dropped items restore");
var restoredCorpse = Object.FindObjectsByType<HostileNpc>().First(n => n.IsDead);
Check(Mathf.Abs(restoredCorpse.RespawnRemaining - expectedCorpse.respawnRemaining) < 2f,
    "Dead enemy and remaining respawn time survive save/load");
Check(Vector3.Distance(restoredCorpse.SpawnPosition, expectedCorpse.spawnPosition) < .01f,
    "Enemy original spawn location survives save/load");
int expectedEnemyCount = Object.FindObjectsByType<HostileNpc>().Length;
Vector3 respawnOrigin = restoredCorpse.SpawnPosition;
typeof(HostileNpc).GetField("respawnAt", flags).SetValue(restoredCorpse, Time.time + .15f);
menu.ResumeGame();
await Wait.Until(() => restoredCorpse == null, timeoutMs: 5000);
menu.PauseGame();
var enemies = Object.FindObjectsByType<HostileNpc>();
Check(enemies.Length == expectedEnemyCount && enemies.Any(n => !n.IsDead && Vector3.Distance(n.SpawnPosition, respawnOrigin) < .01f),
    "Expired respawn replaces corpse at original slot without duplicating enemies");

string corruptPath = Path.GetFullPath("Verification/TestSaves/corrupt.json");
File.WriteAllText(corruptPath, "{broken save");
Check(!GameSaveStore.TryReadAt(corruptPath, out _, out _), "Corrupt save fails safely");
Check(!GameSaveStore.TryReadAt(corruptPath + ".missing", out _, out _), "Missing save fails safely");
Check(!GameSaveStore.TryWriteAt(Path.GetFullPath("Verification/TestSaves"), menu.CaptureGame(), out _),
    "Write failure reports an error instead of claiming success");
menu.ReturnToMain();
report.Add("PASS: Main menu, ESC pause, disk save/load, equipment preview and 30 minute respawn integration.");
File.WriteAllLines("Verification/MenuSaveValidation.txt", report);
return report;
