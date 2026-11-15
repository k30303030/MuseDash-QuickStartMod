using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppDG.Tweening;
using Il2CppSpine.Unity;
using UnityEngine;

namespace InstantReadyGo;

internal static class ElfinIntro {
  private static readonly HashSet<string> Controllers = new(StringComparer.Ordinal) {
    "elfin_angel_Controller", "elfin_carrot_robot_Controller", "elfin_cat_Controller",
    "elfin_death_god_Controller", "elfin_devil_Controller", "elfin_devil_hexie_Controller",
    "elfin_doctor_Controller", "elfin_dragon_girl_Controller", "elfin_egg_Controller",
    "elfin_fan_robot_Controller", "elfin_ghost_Controller", "elfin_lin_Controller",
    "elfin_magic_girl_Controller", "elfin_r6_Controller", "elfin_saya_Controller",
    "elfin_TV_dog_Controller"
  };
  private static readonly int Standby = Animator.StringToHash("Base Layer.standby");

  internal static bool Supports(ElfinCreate owner, out string reason) {
    reason = "elfin or renderer unavailable";
    if (owner == null || !owner || !owner.m_ElfinObject || !owner.m_Renderer || !owner.m_SkeletonMecanim) return false;
    // Several prefabs (e.g. devil Default/Hexie) put the Animator on the active
    // skeleton child. The container root has no Animator; follow the native selection.
    var animator = owner.m_SkeletonMecanim.GetComponent<Animator>();
    reason = "animator, controller or enabled skeleton unavailable";
    if (!animator || !animator.enabled || !animator.runtimeAnimatorController ||
        !owner.m_SkeletonMecanim.enabled ||
        !owner.m_SkeletonMecanim.transform.IsChildOf(owner.m_ElfinObject.transform)) return false;
    var controller = animator.runtimeAnimatorController.name;
    reason = $"controller={controller}: controller is not verified";
    // Unity HasState is false while this newly created Animator is inactive/unbound.
    // The whitelist's authored standby is verified offline; validate HasState only
    // after the native activation and 0.05s initialization window in TryPrepare.
    return Controllers.Contains(controller);
  }

  internal static bool TryPrepare(ElfinCreate owner, Action<string> trace, out string reason) {
    if (!Supports(owner, out reason)) return false;
    var gameObject = owner.m_ElfinObject;
    reason = $"object={gameObject.name}: inactive";
    if (!gameObject.activeInHierarchy || !owner.m_Renderer.enabled) return false;

    var animator = owner.m_SkeletonMecanim.GetComponent<Animator>();
    reason = $"object={gameObject.name}: animator missing or inactive";
    if (animator == null || !animator || !animator.isActiveAndEnabled || !animator.runtimeAnimatorController) return false;
    var controller = animator.runtimeAnimatorController.name;
    reason = $"object={gameObject.name}, controller={controller}: controller or standby is not verified";
    if (!Controllers.Contains(controller) || !animator.HasState(0, Standby)) return false;

    var state = animator.GetCurrentAnimatorStateInfo(0);
    if (state.fullPathHash == 0) { reason = "animator awaiting its first native evaluation"; return false; }
    if (state.IsName("Base Layer.standby")) {
      reason = $"object={gameObject.name}, controller={controller}: already standby";
      return true;
    }

    if (!state.IsName("Base Layer.in")) {
      reason = $"object={gameObject.name}, controller={controller}: non-entrance state retained";
      return true;
    }

    var skeleton = owner.m_SkeletonMecanim;
    reason = $"object={gameObject.name}, controller={controller}: skeleton awaiting its native frame";
    if (skeleton == null || !skeleton || !skeleton.isActiveAndEnabled || !skeleton.wasUpdatedAfterInit) return false;

    animator.Play(Standby, 0, 0f);
    animator.Update(0f);
    // Unity advances the enabled SkeletonMecanim on the next normal frame; do not call its
    // update/apply methods here because those also process Spine events and bone callbacks.
    reason = $"object={gameObject.name}, controller={controller}: standby sampled";
    trace($"Elfin intro skipped: {reason}.");
    return true;
  }

  internal static MethodInfo SequenceTarget() {
    var type = typeof(DOTween);
    return type.GetMethod("Sequence", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null) ??
      throw new MissingMethodException(type.FullName, "Sequence()");
  }

  internal static MethodInfo AppendCallbackTarget() {
    var type = typeof(TweenSettingsExtensions);
    return type.GetMethod("AppendCallback", BindingFlags.Public | BindingFlags.Static, null,
      [typeof(Sequence), typeof(TweenCallback)], null) ??
      throw new MissingMethodException(type.FullName, "AppendCallback(Sequence, TweenCallback)");
  }

  internal static MethodInfo AppendIntervalTarget() {
    var type = typeof(TweenSettingsExtensions);
    return type.GetMethod("AppendInterval", BindingFlags.Public | BindingFlags.Static, null,
      [typeof(Sequence), typeof(float)], null) ??
      throw new MissingMethodException(type.FullName, "AppendInterval(Sequence, Single)");
  }
}
