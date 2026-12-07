using System;
using UnityEngine;

namespace MitarashiDango.FacialExpressionController
{
    [Serializable]
    public class FaceTrackingBlendshapesSetSetting
    {
        public string blendshapesSetName = "";

        [Range(0f, 1f)]
        public float neutralWeight = 1f;

        [Range(0f, 1f)]
        public float expressionWeight = 0f;
    }

    [Serializable]
    public class FaceTrackingBlendshapesSetWeight
    {
        public string blendshapesSetName = "";

        [Range(0f, 1f)]
        public float weight;
    }
}
