using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using AlphaProject;
using UnityEngine;
using Object = UnityEngine.Object;

public static class CaptureFeedbackPreview
{
    private static void Capture(Camera camera, string filename)
    {
        var texture = new RenderTexture(1280, 720, 24);
        var previous = camera.targetTexture;
        var active = RenderTexture.active;
        var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = texture;
            camera.Render();
            RenderTexture.active = texture;
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            image.Apply();
            File.WriteAllBytes("Verification/" + filename, image.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = previous;
            RenderTexture.active = active;
            Object.Destroy(texture);
            Object.Destroy(image);
        }
    }

    public static async Task<string> Main()
    {
        var player = Object.FindAnyObjectByType<FirstPersonController>();
        var camera = player.GetComponentInChildren<Camera>();
        var weapon = player.GetComponent<PrototypeWeapon>();
        typeof(PrototypeWeapon).GetMethod("Fire", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(weapon, new object[] { false });
        var feedback = Object.FindAnyObjectByType<GameplayFeedback>();
        float timeScale = Time.timeScale;
        Time.timeScale = 0f;
        foreach (var ps in feedback.GetComponentsInChildren<ParticleSystem>()) ps.Simulate(.025f, false, false);
        foreach (var ps in feedback.GetComponentsInChildren<ParticleSystem>()) ps.Pause(false);
        try
        {
            await Task.Delay(100);
            Capture(camera, "feedback-muzzle.png");
        }
        finally { Time.timeScale = timeScale; }

        var stage = new GameObject("Temporary animation preview");
        var previewCamera = new GameObject("Temporary preview camera").AddComponent<Camera>();
        try
        {
            // Stage above the map so unrelated scenery cannot obscure the rig preview.
            Vector3 origin = player.transform.position + Vector3.up * 100f;
            previewCamera.transform.position = origin + new Vector3(0f, 1.7f, -7f);
            previewCamera.transform.LookAt(origin + Vector3.up * .9f);
            previewCamera.fieldOfView = 48f;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = new Color(.2f, .25f, .3f);
            var variants = GameplayFeedback.Library.hostileCharacters;
            for (int i = 0; i < variants.Length; i++)
            {
                var clone = Object.Instantiate(variants[i], origin + new Vector3((i - 1.5f) * 1.5f, 0f, 0f), Quaternion.Euler(0, 180, 0), stage.transform);
                clone.GetComponent<Animator>().SetFloat("MoveSpeed", 1.6f);
            }
            await Task.Delay(550);
            Capture(previewCamera, "feedback-enemy-walk.png");
            foreach (var animator in stage.GetComponentsInChildren<Animator>()) animator.SetBool("Dead", true);
            await Task.Delay(2500);
            Capture(previewCamera, "feedback-enemy-death.png");
        }
        finally { Object.Destroy(stage); Object.Destroy(previewCamera.gameObject); }
        return "Captured muzzle flash, four animated HEIST variants, and death poses.";
    }
}
