using System;
using System.Collections.Generic;
using MitarashiDango.FacialExpressionController;
using UnityEditor.Animations;
using UnityEngine;

namespace MitarashiDango.FacialExpressionController.Editor.Builders
{
    public class DefaultFacialExpressionLayerBuilder : LayerBuilderBase
    {
        private const float ReleaseDelayMargin = 0.1f;

        private const float UnityReplacementForZeroTimeScale = 0.01f;

        private readonly FacialExpressionController _fec;
        private readonly Motion _defaultMotion;

        public DefaultFacialExpressionLayerBuilder(AnimationClip blankClip, FacialExpressionController fec, Motion defaultMotion, string waitClipTargetPath) : base(blankClip, waitClipTargetPath)
        {
            _fec = fec;
            _defaultMotion = defaultMotion != null ? defaultMotion : throw new ArgumentNullException(nameof(defaultMotion));
        }

        internal static float GetReleaseDelay(float transitionDuration)
        {
            return Mathf.Max(transitionDuration, 0f) + ReleaseDelayMargin;
        }

        public override AnimatorControllerLayer Build()
        {
            var layer = CreateAnimatorControllerLayer("FEC_DEFAULT_FACIAL_EXPRESSION", 1.0f);
            layer.stateMachine.entryPosition = AnimatorLayout.DefaultEntryPosition;
            layer.stateMachine.anyStatePosition = AnimatorLayout.DefaultAnyStatePosition;

            var releaseDelay = GetReleaseDelay(_fec.transitionDuration);
            var releasingMotion = CreateReleasingMotion(releaseDelay, out var releaseExitTime);

            var initialState = layer.stateMachine.AddState("Initial State", new Vector3(-20, 80, 0));
            initialState.writeDefaultValues = false;
            initialState.motion = blankAnimationClip;

            var inactiveState = layer.stateMachine.AddState("Default Face Inactive", new Vector3(200, 80, 0));
            inactiveState.writeDefaultValues = false;
            inactiveState.motion = blankAnimationClip;

            var activeState = layer.stateMachine.AddState("Default Face Active", new Vector3(200, 0, 0));
            activeState.writeDefaultValues = false;
            activeState.motion = _defaultMotion;

            // このステートは、モードが Inactive になっても、表情適用レイヤーのクロスフェードが終わるまでデフォルトの表情の値を書き続ける
            var releasingState = layer.stateMachine.AddState("Default Face Releasing", new Vector3(450, 40, 0));
            releasingState.writeDefaultValues = false;
            releasingState.speed = 1f;
            releasingState.motion = releasingMotion;

            AnimatorTransitionUtil.AddTransition(initialState, inactiveState)
                .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive)
                .SetImmediateTransitionSettings();

            AnimatorTransitionUtil.AddTransition(initialState, activeState)
                .NotEqual(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive)
                .SetImmediateTransitionSettings();

            AnimatorTransitionUtil.AddTransition(inactiveState, activeState)
                .NotEqual(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive)
                .SetImmediateTransitionSettings();

            AnimatorTransitionUtil.AddTransition(activeState, releasingState)
                .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive)
                .SetImmediateTransitionSettings();

            AnimatorTransitionUtil.AddTransition(releasingState, activeState)
                .NotEqual(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive)
                .SetImmediateTransitionSettings();

            AnimatorTransitionUtil.AddTransition(releasingState, inactiveState)
                .Exec(builder =>
                {
                    builder.SetExitAfterMotionSettings();
                    builder.Transition.exitTime = releaseExitTime;
                });

            return layer;
        }

        internal static float GetLeafPlaybackSpeed(float timeScale)
        {
            return timeScale == 0f ? UnityReplacementForZeroTimeScale : Mathf.Abs(timeScale);
        }

        /// <summary>
        /// BlendTree を再生するステートの長さは、その中の各クリップの再生時間（長さ ÷ |timeScale|）の重み付き平均になるため、最短の再生時間を下回らない。
        /// 全てのクリップの再生時間を releaseDelay 以上に延ばし、exitTime を「releaseDelay ÷ 最短の再生時間」にすると、Releasing ステートに留まる時間は releaseDelay 以上になる。
        /// </summary>
        private Motion CreateReleasingMotion(float releaseDelay, out float exitTime)
        {
            var leafSpeeds = new Dictionary<AnimationClip, float>();
            CollectLeafPlaybackSpeeds(_defaultMotion, 1f, leafSpeeds, new HashSet<Motion>());

            var minLeafDuration = float.PositiveInfinity;
            var transformer = new LeafClipTransformer(clip =>
            {
                // 同じクリップを複数の箇所で使っていても、複製は 1 つだけ作って共有するため、使っている箇所のうち最も速い再生速度に合わせて延ばす
                var speed = leafSpeeds.TryGetValue(clip, out var leafSpeed) ? leafSpeed : 1f;
                var duplicated = FacialExpressionBuildMotions.DuplicateClip(clip);
                AddWaitCurve(duplicated, releaseDelay * speed);
                minLeafDuration = Mathf.Min(minLeafDuration, duplicated.length / speed);
                return duplicated;
            });

            var releasingMotion = transformer.Transform(_defaultMotion);
            if (float.IsPositiveInfinity(minLeafDuration))
            {
                exitTime = 1f;
                return CreateWaitClip("Default Face Releasing", releaseDelay);
            }

            exitTime = Mathf.Min(1f, releaseDelay / minLeafDuration);
            return releasingMotion;
        }

        /// <summary>
        /// 入れ子の BlendTree に設定した timeScale は、Unity ではステートの長さに影響しない。そのため、クリップに直接設定した timeScale だけを集める。
        /// </summary>
        private static void CollectLeafPlaybackSpeeds(Motion motion, float speed, Dictionary<AnimationClip, float> leafSpeeds, HashSet<Motion> visited)
        {
            switch (motion)
            {
                case AnimationClip clip:
                    leafSpeeds[clip] = leafSpeeds.TryGetValue(clip, out var current) ? Mathf.Max(current, speed) : speed;
                    break;
                case BlendTree blendTree:
                    if (!visited.Add(blendTree))
                    {
                        return;
                    }

                    foreach (var child in blendTree.children)
                    {
                        CollectLeafPlaybackSpeeds(child.motion, GetLeafPlaybackSpeed(child.timeScale), leafSpeeds, visited);
                    }

                    break;
            }
        }
    }
}