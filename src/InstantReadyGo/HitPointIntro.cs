using Il2Cpp;
using Il2CppGameLogic;
using InstantReadyGo.Core;
using UnityEngine;

namespace InstantReadyGo;

internal static class HitPointIntro {
  // Verified in the 6.9.0 GameScene Common controller and its scene-05 override.
  private static readonly int Standby = Animator.StringToHash("Base Layer.standby");

  internal static bool TryPrepare(Action<string> trace, out string reason) {
    reason = "music scene unavailable";
    var musicScene = GameMusicScene.instance;
    if (musicScene == null) return false;
    // scene is the last preloaded prefab, not necessarily the active background.
    // Native SceneSubControl.Init uses this same index to create the current markers.
    int currentScene = SceneChangeController.curScene;
    var registry = musicScene.SceneSubCtrls;
    reason = $"currentIndex={currentScene}: current registered SceneSubControl unavailable";
    if (registry == null || !registry.TryGetValue(currentScene, out var control) ||
        !control || !control.gameObject.activeInHierarchy || control.m_SceneIdx != currentScene) return false;
    reason = $"control={control.name}, index={currentScene}: marker reference missing";
    var points = control.m_PointGameObject;
    if (!points) return false;
    reason = $"points={points.name}: inactive";
    if (!points.activeInHierarchy) return false;
    var sub = points.GetComponent<Il2CppAssets.Scripts.UI.GameMain.HitPointSubControl>();
    var animator = sub?.m_Animator;
    reason = $"points={points.name}: animator missing, inactive or without controller";
    if (animator == null || !animator || !animator.isActiveAndEnabled || !animator.runtimeAnimatorController) return false;
    var controller = animator.runtimeAnimatorController.name;
    var road = points.transform.Find("HitPointRoad/HitPointRoadOut");
    var air = points.transform.Find("HitPointAir/HitPointAirOut");
    bool roadActive = road && road.gameObject.activeInHierarchy;
    bool airActive = air && air.gameObject.activeInHierarchy;
    bool standby = animator.HasState(0, Standby);
    reason = $"points={points.name}, controller={controller}, road={roadActive}, air={airActive}, standby={standby}: marker validation rejected";
    if (!IntroStartPolicy.VerifiedMarkers(controller, points.activeInHierarchy,
        roadActive, airActive, standby)) return false;
    // Sample the authored visible state, without touching alpha, speed, other layers or parents.
    animator.Play(Standby, 0, 0f);
    animator.Update(0f);
    trace($"Hit markers ready: {points.name}, sceneIndex={currentScene}, controller={controller}, road={road.name}, air={air.name}.");
    reason = "ready";
    return true;
  }
}
