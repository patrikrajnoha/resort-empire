using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    [RequireComponent(typeof(Graphic))]
    public sealed class BuildingIndicatorGradient : BaseMeshEffect
    {
        private Color top = Color.white;
        private Color bottom = Color.white;

        internal void SetColors(Color upper, Color lower)
        {
            if (top == upper && bottom == lower) return;
            top = upper;
            bottom = lower;
            graphic.SetVerticesDirty();
        }

        public override void ModifyMesh(VertexHelper vertices)
        {
            if (!IsActive() || vertices.currentVertCount == 0) return;
            var vertex = default(UIVertex);
            var minY = float.PositiveInfinity;
            var maxY = float.NegativeInfinity;
            for (var i = 0; i < vertices.currentVertCount; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                minY = Mathf.Min(minY, vertex.position.y);
                maxY = Mathf.Max(maxY, vertex.position.y);
            }

            for (var i = 0; i < vertices.currentVertCount; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                var gradient = Color.Lerp(bottom, top, Mathf.InverseLerp(minY, maxY, vertex.position.y));
                vertex.color = (Color)vertex.color * gradient;
                vertices.SetUIVertex(vertex, i);
            }
        }
    }
}
