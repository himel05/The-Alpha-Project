using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using AlphaProject;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

public static class VerifyGameplayFeedback
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly StringBuilder Report = new StringBuilder();
    private static void Check(bool passed, string message)
    {
        Report.AppendLine((passed ? "PASS " : "FAIL ") + message);
        if (!passed) throw new Exception(message);
    }
    private static object Field(object target, string name) => target.GetType().GetField(name, Private).GetValue(target);
    private static void Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Private).Invoke(target, args);
    private static async Task KeyPress(Key key)
    {
        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
        await Task.Delay(180);
        InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
        await Task.Delay(180);
    }

    public static async Task<string> Main()
    {
        Report.Clear();
        Check(Application.isPlaying, "Play mode active");
        var player = Object.FindAnyObjectByType<FirstPersonController>();
        var weapon = player.GetComponent<PrototypeWeapon>();
        var seat = Object.FindAnyObjectByType<HoundV2DriverSeat>();
        var camera = player.GetComponentInChildren<Camera>(true);
        var originalPosition = player.transform.position;
        var building = player.GetComponent<BasicBuildingMode>();
        bool buildingEnabled = building != null && building.enabled;
        if (building != null)
        {
            if (building.IsActive) Call(building, "ExitMode", false);
            building.enabled = false;
        }
        try
        {
            var library = GameplayFeedback.Library;
            Check(library != null && library.sounds.Length == 33, "33 imported sound cues loaded");
            Check(library.sounds.All(s => s.clips.Length > 0 && s.clips.All(c => c != null)), "Every cue references imported audio");
            Check(library.hostileCharacters.Length == 4 && library.hostileCharacters.All(p => p.GetComponent<Animator>().avatar.isValid), "Four valid HEIST humanoid variants");
            Check(library.hostileCharacters.All(p => p.GetComponentsInChildren<Renderer>(true)
                .All(r => r.sharedMaterials.Where(m => m != null).All(m => m.shader.name.StartsWith("Universal Render Pipeline/")))), "All HEIST materials use URP shaders");
            foreach (var prefab in new[] { library.muzzleFlash, library.impact, library.blood })
                Check(prefab.GetComponentsInChildren<ParticleSystemRenderer>(true).All(r => r.sharedMaterial != null && r.sharedMaterials.Where(m => m != null).All(m => m.shader.isSupported)), prefab.name + " shaders supported");
            Check(!player.IsThirdPerson, "Character is first-person");
            InputSystem.QueueDeltaStateEvent(Mouse.current.scroll, new Vector2(0, -1200));
            await Task.Delay(200);
            Check(!player.IsThirdPerson && Vector3.Distance(camera.transform.position, ((Transform)Field(player, "cameraPivot")).position) < .01f, "Mouse wheel cannot leave first-person");

            int ammunition = (int)Field(weapon, "ammunition");
            Call(weapon, "Fire", false);
            Check((int)Field(weapon, "ammunition") == ammunition - 1, "Firing consumes one round");
            var feedback = Object.FindAnyObjectByType<GameplayFeedback>();
            Check(feedback != null && feedback.GetComponentsInChildren<AudioSource>().Any(s => s.isPlaying && s.clip.name.Contains("gunshot")), "Gunshot audio plays");
            var flash = feedback.GetComponentsInChildren<ParticleSystem>().FirstOrDefault();
            Check(flash != null && flash.isPlaying, "Muzzle FX starts on shot");
            foreach (var ps in feedback.GetComponentsInChildren<ParticleSystem>()) ps.Simulate(.035f, false, false);
            Check(feedback.GetComponentsInChildren<ParticleSystem>().Sum(p => p.particleCount) > 0, "Muzzle emits visible particles");
            await Task.Delay(300);
            Check(feedback.GetComponentsInChildren<ParticleSystem>().Length == 0, "Muzzle returns to pool");
            Call(weapon, "BeginReload");
            Check((float)Field(weapon, "reloadEndTime") > Time.time, "Reload timer starts");
            await Task.Delay(450);
            var model = (GameObject)Field(weapon, "firstPersonModel");
            Vector3 reloadPosition = model.transform.localPosition;
            await Task.Delay(1600);
            Check((int)Field(weapon, "ammunition") == (int)Field(weapon, "magazineSize"), "Reload fills magazine from inventory");
            Check(Vector3.Distance(reloadPosition, model.transform.localPosition) > .04f, "Reload animates and restores gun pose");

            var enemy = Object.FindObjectsByType<HostileNpc>().First();
            var animator = enemy.GetComponentInChildren<Animator>();
            Check(animator != null && animator.isHuman && animator.GetComponent<HostileAnimationFeedback>() != null, "Spawned enemy uses imported animation controller");
            enemy.ApplyDamage(1f);
            await Task.Delay(150);
            Check(animator.GetCurrentAnimatorStateInfo(0).IsName("Hit") || animator.GetNextAnimatorStateInfo(0).IsName("Hit"), "Damage triggers hit animation");
            enemy.ApplyDamage(1000f);
            await Task.Delay(1500);
            Check(animator.GetCurrentAnimatorStateInfo(0).IsName("Death") && enemy.GetComponent<HostileLoot>() != null, "Death animation and corpse loot coexist");
            Check(!animator.GetCurrentAnimatorStateInfo(0).loop, "Death holds final pose instead of looping");

            Call(seat, "EnterVehicle");
            await Task.Delay(400);
            var follow = camera.GetComponent<HoundV2FollowCamera>();
            Check(seat.IsDriving && follow.enabled && !player.enabled, "Vehicle camera takes control");
            Check(seat.GetComponents<AudioSource>().Any(s => s.loop && s.isPlaying), "Vehicle engine loops play while occupied");
            int initial = follow.DistanceStep;
            await KeyPress(Key.C);
            Check(follow.DistanceStep == (initial + 1) % 3, "C selects camera step 2");
            await KeyPress(Key.C);
            Check(follow.DistanceStep == (initial + 2) % 3, "C selects camera step 3");
            await KeyPress(Key.C);
            Check(follow.DistanceStep == initial, "C cycles back to camera step 1");
            Call(seat, "ExitVehicle");
            await Task.Delay(500);
            Check(!seat.IsDriving && player.enabled && !follow.enabled && !player.IsThirdPerson, "Exit restores first-person control");
            Check(Vector3.Distance(camera.transform.position, ((Transform)Field(player, "cameraPivot")).position) < .01f, "Exit restores camera to eye position");

            GameplayFeedback.Sound("Pickup", player.transform.position);
            Time.timeScale = 0f;
            await Task.Delay(150);
            Check(feedback.GetComponentsInChildren<AudioSource>().All(s => !s.isPlaying), "Inventory pause pauses one-shot audio");
            Time.timeScale = 1f;
            await Task.Delay(150);
            Report.AppendLine("COMPLETE");
        }
        finally
        {
            Time.timeScale = 1f;
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            if (seat.IsDriving) Call(seat, "ExitVehicle");
            if (building != null) building.enabled = buildingEnabled;
            player.RespawnAt(originalPosition);
            File.WriteAllText("Verification/GameplayFeedbackPlayTest.txt", Report.ToString());
        }
        return Report.ToString();
    }
}
