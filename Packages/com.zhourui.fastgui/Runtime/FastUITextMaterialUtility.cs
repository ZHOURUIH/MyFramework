using UnityEngine;

public static class FastUITextMaterialUtility
{
	public static readonly int ID_OutlineColor = Shader.PropertyToID("_OutlineColor");
	public static readonly int ID_OutlineWidth = Shader.PropertyToID("_OutlineWidth");
	public static readonly int ID_UnderlayColor = Shader.PropertyToID("_UnderlayColor");
	public static readonly int ID_UnderlayOffsetY = Shader.PropertyToID("_UnderlayOffsetY");
	public static float getPadding(Material material, bool extraPadding = false)
	{
		if (material == null)
		{
			return 0.0f;
		}
		int extra = extraPadding ? 4 : 0;
		if (!material.HasProperty("_GradientScale"))
		{
			return extra + 1.0f;
		}
		float scaleRatio = material.HasProperty("_ScaleRatioA") ? material.GetFloat("_ScaleRatioA") : 1.0f;
		float faceDilate = material.HasProperty("_FaceDilate") ? material.GetFloat("_FaceDilate") * scaleRatio : 0.0f;
		float faceSoftness = material.HasProperty("_OutlineSoftness") ? material.GetFloat("_OutlineSoftness") * scaleRatio : 0.0f;
		float outline = material.HasProperty("_OutlineWidth") ? material.GetFloat("_OutlineWidth") * scaleRatio : 0.0f;
		float padding = Mathf.Max(outline + faceSoftness + faceDilate, faceDilate);
		if (material.IsKeywordEnabled("UNDERLAY_ON") && material.HasProperty(ID_UnderlayOffsetY))
		{
			float ratio = material.GetFloat("_ScaleRatioC");
			float offset = Mathf.Max(Mathf.Abs(material.GetFloat("_UnderlayOffsetX")), Mathf.Abs(material.GetFloat(ID_UnderlayOffsetY)));
			padding = Mathf.Max(padding, (offset + material.GetFloat("_UnderlayDilate") + material.GetFloat("_UnderlaySoftness")) * ratio);
		}
		float gradient = material.GetFloat("_GradientScale");
		padding = Mathf.Min(padding * gradient + extra, gradient);
		return padding + 1.25f;
	}
	public static float getPadding(Material material, bool extraPadding, bool isBold)
	{
		float padding = getPadding(material, extraPadding);
		if (!isBold || material == null || !material.HasProperty("_WeightBold"))
		{
			return padding;
		}
		float gradient = material.GetFloat("_GradientScale");
		float weightPadding = material.GetFloat("_WeightBold") * material.GetFloat("_ScaleRatioA") * 0.25f * gradient;
		return Mathf.Min(padding + weightPadding, gradient);
	}
}
