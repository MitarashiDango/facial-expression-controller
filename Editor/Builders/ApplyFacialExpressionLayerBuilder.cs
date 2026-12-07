using System;
using System.Collections.Generic;
using System.Linq;
using MitarashiDango.FacialExpressionController;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDKBase;

namespace MitarashiDango.FacialExpressionController.Editor.Builders
{
    public class ApplyFacialExpressionLayerBuilder : LayerBuilderBase
    {
        private readonly FacialExpressionController _fec;
        private readonly FacialExpressionBuildMotions _buildMotions;
        private readonly FaceTrackingBlendshapesSetBehaviourBuilder _faceTrackingBehaviourBuilder;

        public ApplyFacialExpressionLayerBuilder(AnimationClip blankClip, FacialExpressionController fec, FacialExpressionBuildMotions buildMotions)
            : base(blankClip)
        {
            _fec = fec;
            _buildMotions = buildMotions ?? throw new ArgumentNullException(nameof(buildMotions));
            _faceTrackingBehaviourBuilder = new FaceTrackingBlendshapesSetBehaviourBuilder(fec);
        }

        public override AnimatorControllerLayer Build()
        {
            var layer = CreateAnimatorControllerLayer("FEC_APPLY_FACIAL_EXPRESSION", 1.0f);

            layer.stateMachine.entryPosition = AnimatorLayout.DefaultEntryPosition;
            layer.stateMachine.exitPosition = new Vector3(1000, 300, 0);
            layer.stateMachine.anyStatePosition = AnimatorLayout.DefaultAnyStatePosition;

            var inactiveState = layer.stateMachine.AddState("Inactive", new Vector3(500, 0, 0));
            inactiveState.writeDefaultValues = false;
            inactiveState.motion = blankAnimationClip;
            inactiveState.behaviours = _faceTrackingBehaviourBuilder.BuildNeutralBehaviours();

            var danceModeState = layer.stateMachine.AddState("Dance Mode", new Vector3(500, 80, 0));
            danceModeState.writeDefaultValues = false;
            danceModeState.motion = blankAnimationClip;
            danceModeState.behaviours = new StateMachineBehaviour[]
            {
                CreateVRCAnimatorTrackingControl(VRC_AnimatorTrackingControl.TrackingType.Animation, VRC_AnimatorTrackingControl.TrackingType.Animation)
            }.Concat(_faceTrackingBehaviourBuilder.BuildNeutralBehaviours()).ToArray();

            var afkState = layer.stateMachine.AddState("AFK", new Vector3(500, 160, 0));
            afkState.writeDefaultValues = false;
            afkState.motion = blankAnimationClip;
            afkState.behaviours = _faceTrackingBehaviourBuilder.BuildNeutralBehaviours();

            var neutralState = layer.stateMachine.AddState("Neutral", new Vector3(500, 240, 0));
            neutralState.writeDefaultValues = false;
            neutralState.motion = blankAnimationClip; // MEMO まばたき等をアニメーションで表現する場合、ここで設定する (設定する場合、目と口のトラッキングタイプを Animation にする)
            neutralState.behaviours = new StateMachineBehaviour[]
            {
                CreateVRCAnimatorTrackingControl(VRC_AnimatorTrackingControl.TrackingType.Tracking, VRC_AnimatorTrackingControl.TrackingType.Tracking)
            }.Concat(_faceTrackingBehaviourBuilder.BuildNeutralBehaviours()).ToArray();

            var gestureFacialExpressionsStateMachine = layer.stateMachine.AddStateMachine("Facial Expressions (Gesture)", new Vector3(500, 320, 0));
            gestureFacialExpressionsStateMachine.entryPosition = AnimatorLayout.DefaultEntryPosition;
            gestureFacialExpressionsStateMachine.exitPosition = new Vector3(1000, 0, 0);
            gestureFacialExpressionsStateMachine.anyStatePosition = AnimatorLayout.DefaultAnyStatePosition;
            gestureFacialExpressionsStateMachine.parentStateMachinePosition = new Vector3(1000, 320, 0);

            var selectedFacialExpressionsStateMachine = layer.stateMachine.AddStateMachine("Facial Expressions (Selected)", new Vector3(500, 400, 0));
            selectedFacialExpressionsStateMachine.entryPosition = AnimatorLayout.DefaultEntryPosition;
            selectedFacialExpressionsStateMachine.exitPosition = new Vector3(1000, 0, 0);
            selectedFacialExpressionsStateMachine.anyStatePosition = AnimatorLayout.DefaultAnyStatePosition;
            selectedFacialExpressionsStateMachine.parentStateMachinePosition = new Vector3(1000, 320, 0);

            // =========================================================
            // 基本ステートのトランジション設定
            // =========================================================

            AnimatorTransitionUtil.AddEntryTransition(layer.stateMachine, inactiveState)
                .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive);

            AnimatorTransitionUtil.AddExitTransition(inactiveState)
                .NotEqual(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive)
                .SetImmediateTransitionSettings();

            AnimatorTransitionUtil.AddEntryTransition(layer.stateMachine, neutralState)
                .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Neutral);

            AnimatorTransitionUtil.AddExitTransition(neutralState)
                .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive)
                .SetImmediateTransitionSettings();

            // 表情が変化した場合に適用されるトランジション設定
            AnimatorTransitionUtil.AddExitTransition(neutralState)
                .Greater(SyncParameters.FacialExpressionMode, FacialExpressionModeType.LeftHandGesture - 1)
                .Less(SyncParameters.FacialExpressionMode, FacialExpressionModeType.SelectedFacialExpressionInMenu + 1)
                .Exec(SetCrossFadeStateTransitionSettings);

            var immediateModes = new[]
            {
                FacialExpressionModeType.DanceMode,
                FacialExpressionModeType.AFKMode
            };

            foreach (var mode in immediateModes)
            {
                AnimatorTransitionUtil.AddExitTransition(neutralState)
                    .Equals(SyncParameters.FacialExpressionMode, mode)
                    .SetImmediateTransitionSettings();
            }

            // 表情設定用サブステートマシンへのトランジション
            AnimatorTransitionUtil.AddEntryTransition(layer.stateMachine, gestureFacialExpressionsStateMachine)
                .Greater(SyncParameters.FacialExpressionMode, FacialExpressionModeType.LeftHandGesture - 1)
                .Less(SyncParameters.FacialExpressionMode, FacialExpressionModeType.RightHandGestureFixed + 1);

            AnimatorTransitionUtil.AddExitTransition(gestureFacialExpressionsStateMachine, layer.stateMachine);

            AnimatorTransitionUtil.AddEntryTransition(layer.stateMachine, selectedFacialExpressionsStateMachine)
                .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.SelectedFacialExpressionInMenu);

            AnimatorTransitionUtil.AddExitTransition(selectedFacialExpressionsStateMachine, layer.stateMachine);

            // 個別ステート（ダンスモード等）へのトランジション
            AddSimpleModeTransition(layer.stateMachine, danceModeState, FacialExpressionModeType.DanceMode);
            AddSimpleModeTransition(layer.stateMachine, afkState, FacialExpressionModeType.AFKMode);

            var gestureFacialExpressions = _fec.facialExpressionGesturePresets
                .SelectMany(x => x != null
                    ? new List<FacialExpression> { x.fist, x.handOpen, x.fingerPoint, x.victory, x.rockNRoll, x.handGun, x.thumbsUp }
                    : new List<FacialExpression> { null, null, null, null, null, null, null })
                .Select((v, i) => new { v, i })
                .GroupBy(x => x.i / FacialExpressionNumbering.StateGroupSize)
                .Select(g => g.Select(x => x.v).ToList())
                .ToList();

            for (var i = 0; i < gestureFacialExpressions.Count; i++)
            {
                var groupBaseNumber = i * FacialExpressionNumbering.StateGroupSize;
                var stateMachine = gestureFacialExpressionsStateMachine.AddStateMachine($"Facial Expression Gesture Preset ({groupBaseNumber + 1} ~ {groupBaseNumber + gestureFacialExpressions[i].Count})", new Vector3(500, AnimatorLayout.RowSpacing * i, 0));
                stateMachine.entryPosition = AnimatorLayout.DefaultEntryPosition;
                stateMachine.exitPosition = new Vector3(1000, 0, 0);
                stateMachine.anyStatePosition = AnimatorLayout.DefaultAnyStatePosition;
                stateMachine.parentStateMachinePosition = new Vector3(1000, 320, 0);

                AnimatorTransitionUtil.AddEntryTransition(gestureFacialExpressionsStateMachine, stateMachine)
                    .Greater(SyncParameters.CurrentFacialExpressionNumber, groupBaseNumber)
                    .Less(SyncParameters.CurrentFacialExpressionNumber, groupBaseNumber + gestureFacialExpressions[i].Count + 1);

                AnimatorTransitionUtil.AddExitTransition(stateMachine, gestureFacialExpressionsStateMachine);

                for (var j = 0; j < gestureFacialExpressions[i].Count; j++)
                {
                    var facialExpressionNumber = groupBaseNumber + j + 1;
                    var childStateMachine = CreateGestureFacialExpressionSubStateMachine(stateMachine, gestureFacialExpressions[i][j], facialExpressionNumber, new Vector3(500, AnimatorLayout.RowSpacing * j, 0));

                    AnimatorTransitionUtil.AddEntryTransition(stateMachine, childStateMachine)
                        .Equals(SyncParameters.CurrentFacialExpressionNumber, facialExpressionNumber);

                    AnimatorTransitionUtil.AddExitTransition(childStateMachine, stateMachine);
                }
            }

            var selectedFacialExpressions = FacialExpressionBuildUtil.GetValidGroups(_fec)
                .SelectMany(x => x.facialExpressions)
                .Select((v, i) => new { v, i })
                .GroupBy(x => x.i / FacialExpressionNumbering.StateGroupSize)
                .Select(g => g.Select(x => x.v).ToList())
                .ToList();

            for (var i = 0; i < selectedFacialExpressions.Count; i++)
            {
                var groupBaseNumber = i * FacialExpressionNumbering.StateGroupSize;
                var stateMachine = selectedFacialExpressionsStateMachine.AddStateMachine($"Selected Facial Expression Group ({groupBaseNumber + 1} ~ {groupBaseNumber + selectedFacialExpressions[i].Count})", new Vector3(500, AnimatorLayout.RowSpacing * i, 0));
                stateMachine.entryPosition = AnimatorLayout.DefaultEntryPosition;
                stateMachine.exitPosition = new Vector3(1000, 0, 0);
                stateMachine.anyStatePosition = AnimatorLayout.DefaultAnyStatePosition;
                stateMachine.parentStateMachinePosition = new Vector3(1000, 320, 0);

                AnimatorTransitionUtil.AddEntryTransition(selectedFacialExpressionsStateMachine, stateMachine)
                    .Greater(SyncParameters.CurrentFacialExpressionNumber, groupBaseNumber)
                    .Less(SyncParameters.CurrentFacialExpressionNumber, groupBaseNumber + selectedFacialExpressions[i].Count + 1);

                AnimatorTransitionUtil.AddExitTransition(stateMachine, selectedFacialExpressionsStateMachine);

                for (var j = 0; j < selectedFacialExpressions[i].Count; j++)
                {
                    var facialExpressionNumber = groupBaseNumber + j + 1;
                    var state = CreateFacialExpressionState(stateMachine, $"Selected Facial Expression ({facialExpressionNumber})", selectedFacialExpressions[i][j], SyncParameters.LockedFacialExpressionWeight, new Vector3(500, AnimatorLayout.RowSpacing * j, 0));

                    AnimatorTransitionUtil.AddEntryTransition(stateMachine, state)
                        .Equals(SyncParameters.CurrentFacialExpressionNumber, facialExpressionNumber);

                    AnimatorTransitionUtil.AddExitTransition(state)
                        .Greater(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Neutral - 1)
                        .Less(SyncParameters.FacialExpressionMode, FacialExpressionModeType.RightHandGestureFixed + 1)
                        .Exec(SetCrossFadeStateTransitionSettings);

                    AnimatorTransitionUtil.AddExitTransition(state)
                        .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.SelectedFacialExpressionInMenu)
                        .NotEqual(SyncParameters.CurrentFacialExpressionNumber, facialExpressionNumber)
                        .Exec(SetCrossFadeStateTransitionSettings);

                    AnimatorTransitionUtil.AddExitTransition(state)
                        .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive)
                        .SetImmediateTransitionSettings();

                    foreach (var mode in immediateModes)
                    {
                        AnimatorTransitionUtil.AddExitTransition(state)
                            .Equals(SyncParameters.FacialExpressionMode, mode)
                            .SetImmediateTransitionSettings();
                    }
                }
            }

            return layer;
        }

        private void AddSimpleModeTransition(AnimatorStateMachine stateMachine, AnimatorState state, int modeValue)
        {
            AnimatorTransitionUtil.AddEntryTransition(stateMachine, state)
                .Equals(SyncParameters.FacialExpressionMode, modeValue);

            AnimatorTransitionUtil.AddExitTransition(state)
                .NotEqual(SyncParameters.FacialExpressionMode, modeValue)
                .SetImmediateTransitionSettings();
        }

        private AnimatorStateMachine CreateGestureFacialExpressionSubStateMachine(
            AnimatorStateMachine parentStateMachine,
            FacialExpression facialExpression,
            int facialExpressionNumber,
            Vector3 position)
        {
            var facialExpressionName = $"Gesture Facial Expression ({(string.IsNullOrEmpty(facialExpression?.FacialExpressionName) ? facialExpressionNumber.ToString() : facialExpression?.FacialExpressionName)})";

            var stateMachine = parentStateMachine.AddStateMachine(facialExpressionName, position);
            stateMachine.entryPosition = new Vector3(0, 2 * AnimatorLayout.RowSpacing, 0);
            stateMachine.exitPosition = new Vector3(1000, 2 * AnimatorLayout.RowSpacing, 0);
            stateMachine.anyStatePosition = AnimatorLayout.DefaultAnyStatePosition;
            stateMachine.parentStateMachinePosition = new Vector3(1000, 320, 0);

            var leftGestureState = CreateFacialExpressionState(stateMachine, "Left Gesture", facialExpression, VRCParameters.GESTURE_LEFT_WEIGHT, new Vector3(300, 0, 0));
            var leftGestureFixedState = CreateFacialExpressionState(stateMachine, "Left Gesture (Fixed)", facialExpression, SyncParameters.LockedFacialExpressionWeight, new Vector3(700, 0, 0));
            var rightGestureState = CreateFacialExpressionState(stateMachine, "Right Gesture", facialExpression, VRCParameters.GESTURE_RIGHT_WEIGHT, new Vector3(300, 320, 0));
            var rightGestureFixedState = CreateFacialExpressionState(stateMachine, "Right Gesture (Fixed)", facialExpression, SyncParameters.LockedFacialExpressionWeight, new Vector3(700, 320, 0));

            // ハンドジェスチャー用ステート
            var stateDefinitions = new[]
            {
                new { State = leftGestureState, Mode = FacialExpressionModeType.LeftHandGesture },
                new { State = leftGestureFixedState, Mode = FacialExpressionModeType.LeftHandGestureFixed },
                new { State = rightGestureState, Mode = FacialExpressionModeType.RightHandGesture },
                new { State = rightGestureFixedState, Mode = FacialExpressionModeType.RightHandGestureFixed }
            };

            foreach (var src in stateDefinitions)
            {
                // Entry遷移
                AnimatorTransitionUtil.AddEntryTransition(stateMachine, src.State)
                    .Equals(SyncParameters.FacialExpressionMode, src.Mode);

                // 相互遷移
                foreach (var dest in stateDefinitions)
                {
                    if (src.Mode == dest.Mode)
                    {
                        continue;
                    }

                    AnimatorTransitionUtil.AddTransition(src.State, dest.State)
                        .Equals(SyncParameters.FacialExpressionMode, dest.Mode)
                        .Equals(SyncParameters.CurrentFacialExpressionNumber, facialExpressionNumber)
                        .SetImmediateTransitionSettings();
                }

                // Exit遷移の追加
                AnimatorTransitionUtil.AddExitTransition(src.State)
                    .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Inactive)
                    .SetImmediateTransitionSettings();

                AnimatorTransitionUtil.AddExitTransition(src.State)
                    .Greater(SyncParameters.FacialExpressionMode, FacialExpressionModeType.Neutral - 1)
                    .Less(SyncParameters.FacialExpressionMode, FacialExpressionModeType.RightHandGestureFixed + 1)
                    .NotEqual(SyncParameters.CurrentFacialExpressionNumber, facialExpressionNumber)
                    .Exec(SetCrossFadeStateTransitionSettings);

                AnimatorTransitionUtil.AddExitTransition(src.State)
                    .Equals(SyncParameters.FacialExpressionMode, FacialExpressionModeType.SelectedFacialExpressionInMenu)
                    .Exec(SetCrossFadeStateTransitionSettings);

                // その他（Dance, AFK）
                var immediateModes = new[]
                {
                    FacialExpressionModeType.DanceMode,
                    FacialExpressionModeType.AFKMode
                };

                foreach (var mode in immediateModes)
                {
                    AnimatorTransitionUtil.AddExitTransition(src.State)
                        .Equals(SyncParameters.FacialExpressionMode, mode)
                        .SetImmediateTransitionSettings();
                }
            }

            return stateMachine;
        }

        private AnimatorState CreateFacialExpressionState(AnimatorStateMachine stateMachine, string stateName, FacialExpression facialExpression, Parameter motionTimeParameter, Vector3 position)
        {
            return CreateFacialExpressionState(stateMachine, stateName, facialExpression, motionTimeParameter.name, position);
        }

        private AnimatorState CreateFacialExpressionState(AnimatorStateMachine stateMachine, string stateName, FacialExpression facialExpression, string motionTimeParameterName, Vector3 position)
        {
            var state = stateMachine.AddState(stateName, position);
            state.speed = _fec.transitionDuration > 0 ? 1f / _fec.transitionDuration : 0f;
            state.writeDefaultValues = false;
            var motion = _buildMotions.GetExpressionMotion(facialExpression);
            state.motion = motion != null ? motion : blankAnimationClip;

            if (!string.IsNullOrEmpty(motionTimeParameterName))
            {
                state.timeParameterActive = true;
                state.timeParameter = motionTimeParameterName;
            }

            var faceTrackingBehaviours = motion != null
                ? _faceTrackingBehaviourBuilder.BuildExpressionBehaviours(facialExpression)
                : _faceTrackingBehaviourBuilder.BuildNeutralBehaviours();
            state.behaviours = new StateMachineBehaviour[]
            {
                CreateVRCAnimatorTrackingControl(
                    GetTrackingType(facialExpression?.eyeControlType ?? TrackingControlType.Tracking),
                    GetTrackingType(facialExpression?.mouthControlType ?? TrackingControlType.Tracking)
                )
            }.Concat(faceTrackingBehaviours).ToArray();

            return state;
        }

        private VRC_AnimatorTrackingControl.TrackingType GetTrackingType(TrackingControlType trackingControlType)
        {
            switch (trackingControlType)
            {
                case TrackingControlType.Animation:
                    return VRC_AnimatorTrackingControl.TrackingType.Animation;
                case TrackingControlType.Tracking:
                    return VRC_AnimatorTrackingControl.TrackingType.Tracking;
                default:
                    return VRC_AnimatorTrackingControl.TrackingType.NoChange;
            }
        }

        private void SetCrossFadeStateTransitionSettings(AnimatorStateTransitionBuilder builder)
        {
            var transition = builder.Transition;
            transition.hasExitTime = false;
            transition.exitTime = 0;
            transition.hasFixedDuration = true;
            transition.duration = _fec.transitionDuration;
            transition.offset = 0;
            transition.interruptionSource = TransitionInterruptionSource.None;
            transition.orderedInterruption = true;
        }
    }
}
