// ============================================================
// SmokeVFXBuilder — 포구 연기 / 매연 VFX 프리팹 자동 생성
//
// [사용법]
//   Unity 메뉴 → IronSarcophagus → VFX → Build Smoke Prefabs
//   실행 후 Assets/01_Project/02_Prefabs/03_VFX/ 에 아래 파일 생성:
//     - Tex_SmokeParticle.png    (소프트 원형 파티클 텍스처)
//     - VFX_MuzzleSmoke.prefab   (포구 회색 연기)
//     - VFX_ExhaustSmoke.prefab  (배기 검은 매연)
//     - Mat_SmokeGray.mat        (공용 회색 연기 머티리얼)
//     - Mat_SmokeBlack.mat       (공용 검은 매연 머티리얼)
//
// [FireSystem 연결]
//   Muzzle Smoke VFX 슬롯에 VFX_MuzzleSmoke 프리팹의 인스턴스를 연결
//
// [ExhaustVFX 연결]
//   Exhaust Points → VFX 슬롯에 VFX_ExhaustSmoke 프리팹의 인스턴스를 연결
//   (ExhaustVFX가 없는 상태에서도 Idle 매연이 기본으로 나옴)
// ============================================================

#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace IronSarcophagus.Editor
{
    public static class SmokeVFXBuilder
    {
        private const string OutputPath = "Assets/01_Project/02_Prefabs/03_VFX";

        [MenuItem("IronSarcophagus/VFX/Build Smoke Prefabs")]
        private static void BuildAll()
        {
            var tex = BuildSmokeTexture();

            var matGray  = BuildMaterial("Mat_SmokeGray",  tex, new Color(0.72f, 0.72f, 0.72f, 0.85f));
            var matBlack = BuildMaterial("Mat_SmokeBlack", tex, new Color(0.08f, 0.08f, 0.08f, 0.85f));

            BuildMuzzleSmoke(matGray);
            BuildExhaustSmoke(matBlack);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[SmokeVFXBuilder] 완료: VFX_MuzzleSmoke.prefab, VFX_ExhaustSmoke.prefab 생성됨");
        }

        // ─────────────────────────────────────────────────────────────────
        //  소프트 원형 파티클 텍스처 생성 (128×128, 방사형 그라디언트)
        // ─────────────────────────────────────────────────────────────────
        private static Texture2D BuildSmokeTexture()
        {
            const int Size   = 128;
            const float Half = Size * 0.5f;

            var tex = new Texture2D(Size, Size, TextureFormat.ARGB32, false);
            var pixels = new Color[Size * Size];

            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float dx   = (x - Half) / Half;
                float dy   = (y - Half) / Half;
                float dist = Mathf.Sqrt(dx * dx + dy * dy); // 0(중심)~1(가장자리)

                // 소프트 엣지: smoothstep으로 0.0~0.85 범위에서 불투명, 이후 페이드
                float alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dist - 0.0f) / 0.85f));
                // 중심부를 약간 더 불투명하게 (부피감)
                alpha = Mathf.Pow(alpha, 0.7f);

                pixels[y * Size + x] = new Color(1f, 1f, 1f, alpha);
            }

            tex.SetPixels(pixels);
            tex.Apply();

            string texPath = $"{OutputPath}/Tex_SmokeParticle.png";
            System.IO.File.WriteAllBytes(
                System.IO.Path.Combine(Application.dataPath, "../", texPath),
                tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(texPath);

            // 텍스처 임포트 설정 — 알파 채널 활성화
            var importer = (TextureImporter)AssetImporter.GetAtPath(texPath);
            if (importer != null)
            {
                importer.textureType        = TextureImporterType.Default;
                importer.alphaIsTransparency = true;
                importer.alphaSource        = TextureImporterAlphaSource.FromInput;
                importer.mipmapEnabled      = false;
                importer.filterMode         = FilterMode.Bilinear;
                importer.SaveAndReimport();
            }

            Debug.Log($"[SmokeVFXBuilder] 저장: {texPath}");
            return AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        }

        // ─────────────────────────────────────────────────────────────────
        //  공용 파티클 머티리얼 생성 (URP Particles/Unlit, 알파 블렌드)
        // ─────────────────────────────────────────────────────────────────
        private static Material BuildMaterial(string name, Texture2D tex, Color baseColor)
        {
            // URP Particles/Unlit 셰이더 우선 탐색, 없으면 레거시 Particles/Alpha Blended
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                      ?? Shader.Find("Particles/Alpha Blended")
                      ?? Shader.Find("Particles/Standard Unlit");

            if (shader == null)
            {
                Debug.LogWarning("[SmokeVFXBuilder] 파티클 셰이더를 찾지 못했습니다. " +
                                 "머티리얼을 수동으로 지정해주세요.");
                shader = Shader.Find("Standard");
            }

            var mat = new Material(shader);
            mat.name = name;

            // 텍스처 할당
            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap"))   mat.SetTexture("_BaseMap",   tex); // URP
                if (mat.HasProperty("_MainTex"))   mat.SetTexture("_MainTex",   tex); // 레거시
            }
            // URP Particles/Unlit 프로퍼티
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", baseColor);
            // 레거시 / 공용
            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", baseColor);
            // 알파 블렌드 모드 설정 (URP surface type = Transparent)
            if (mat.HasProperty("_Surface"))
                mat.SetFloat("_Surface", 1f);   // 1 = Transparent
            if (mat.HasProperty("_Blend"))
                mat.SetFloat("_Blend", 0f);     // 0 = Alpha
            if (mat.HasProperty("_SrcBlend"))
                mat.SetFloat("_SrcBlend", 5f);  // SrcAlpha
            if (mat.HasProperty("_DstBlend"))
                mat.SetFloat("_DstBlend", 10f); // OneMinusSrcAlpha
            if (mat.HasProperty("_ZWrite"))
                mat.SetFloat("_ZWrite", 0f);

            mat.renderQueue = 3000; // Transparent queue

            // Soft Particles — 지오메트리 교차면을 날카롭게 자르지 않고 페이드
            // (URP 카메라에 Depth Texture가 활성화되어 있어야 동작)
            if (mat.HasProperty("_SoftParticlesEnabled"))
            {
                mat.SetFloat("_SoftParticlesEnabled", 1f);
                mat.EnableKeyword("_SOFTPARTICLES_ON");
            }
            if (mat.HasProperty("_SoftParticlesFadeParams"))
                mat.SetVector("_SoftParticlesFadeParams", new Vector4(0f, 1.5f, 0f, 0f));
            // 카메라 근접 시에도 페이드 (선택적)
            if (mat.HasProperty("_CameraFadingEnabled"))
                mat.SetFloat("_CameraFadingEnabled", 1f);
            if (mat.HasProperty("_CameraFadeParams"))
                mat.SetVector("_CameraFadeParams", new Vector4(0.5f, 2f, 0f, 0f));

            string path = $"{OutputPath}/{name}.mat";
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // ─────────────────────────────────────────────────────────────────
        //  포구 회색 연기
        // ─────────────────────────────────────────────────────────────────
        private static void BuildMuzzleSmoke(Material mat)
        {
            var go = new GameObject("VFX_MuzzleSmoke");
            var ps = go.AddComponent<ParticleSystem>();
            var pr = go.GetComponent<ParticleSystemRenderer>();

            // ── Main ─────────────────────────────────────────────────────
            var main = ps.main;
            main.duration        = 2f;
            main.loop            = false;
            main.playOnAwake     = false;
            main.startLifetime   = new ParticleSystem.MinMaxCurve(2f, 4f);
            main.startSpeed      = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
            main.startSize       = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
            main.startRotation   = new ParticleSystem.MinMaxCurve(0f, 360f * Mathf.Deg2Rad);
            main.startColor      = new ParticleSystem.MinMaxGradient(
                new Color(0.75f, 0.75f, 0.75f, 0.9f),
                new Color(0.55f, 0.55f, 0.55f, 0.6f));
            main.gravityModifier = new ParticleSystem.MinMaxCurve(-0.05f, -0.15f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles    = 60;
            main.stopAction      = ParticleSystemStopAction.None;

            // ── Emission — 발사 순간 버스트 ──────────────────────────────
            var emission = ps.emission;
            emission.enabled      = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 10, 18, 1, 0f) });

            // ── Shape ─────────────────────────────────────────────────────
            var shape = ps.shape;
            shape.enabled    = true;
            shape.shapeType  = ParticleSystemShapeType.Cone;
            shape.angle      = 18f;
            shape.radius     = 0.04f;

            // ── Color over Lifetime ───────────────────────────────────────
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var colGrad = new Gradient();
            colGrad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.5f, 0.4f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(colGrad);

            // ── Size over Lifetime ────────────────────────────────────────
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.3f), new Keyframe(0.3f, 1f), new Keyframe(1f, 2.2f)));

            // ── Rotation over Lifetime ────────────────────────────────────
            var rol = ps.rotationOverLifetime;
            rol.enabled = true;
            rol.z = new ParticleSystem.MinMaxCurve(-30f * Mathf.Deg2Rad, 30f * Mathf.Deg2Rad);

            // ── Noise ─────────────────────────────────────────────────────
            var noise = ps.noise;
            noise.enabled     = true;
            noise.strength    = new ParticleSystem.MinMaxCurve(0.3f);
            noise.frequency   = 0.6f;
            noise.scrollSpeed = new ParticleSystem.MinMaxCurve(0.1f);
            noise.damping     = true;

            // ── Renderer ─────────────────────────────────────────────────
            pr.renderMode   = ParticleSystemRenderMode.Billboard;
            pr.material     = mat;
            pr.sortingOrder = 1;

            SavePrefab(go, "VFX_MuzzleSmoke");
            Object.DestroyImmediate(go);
        }

        // ─────────────────────────────────────────────────────────────────
        //  배기 검은 매연
        // ─────────────────────────────────────────────────────────────────
        private static void BuildExhaustSmoke(Material mat)
        {
            var go = new GameObject("VFX_ExhaustSmoke");
            var ps = go.AddComponent<ParticleSystem>();
            var pr = go.GetComponent<ParticleSystemRenderer>();

            // ── Main ─────────────────────────────────────────────────────
            var main = ps.main;
            main.duration        = 1f;
            main.loop            = true;
            main.playOnAwake     = true;
            main.startLifetime   = new ParticleSystem.MinMaxCurve(1.5f, 3f);
            main.startSpeed      = new ParticleSystem.MinMaxCurve(0.4f, 1.2f);
            main.startSize       = new ParticleSystem.MinMaxCurve(0.08f, 0.2f);
            main.startRotation   = new ParticleSystem.MinMaxCurve(0f, 360f * Mathf.Deg2Rad);
            main.startColor      = new ParticleSystem.MinMaxGradient(
                new Color(0.08f, 0.08f, 0.08f, 0.85f),
                new Color(0.18f, 0.15f, 0.12f, 0.6f));
            main.gravityModifier = new ParticleSystem.MinMaxCurve(-0.08f, -0.2f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles    = 80;
            main.stopAction      = ParticleSystemStopAction.None;

            // ── Emission — 기본 5 (ExhaustVFX가 런타임에 덮어씀) ─────────
            var emission = ps.emission;
            emission.enabled      = true;
            emission.rateOverTime = 5f;   // Idle 수준 기본값

            // ── Shape ─────────────────────────────────────────────────────
            var shape = ps.shape;
            shape.enabled   = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle     = 12f;
            shape.radius    = 0.025f;

            // ── Color over Lifetime — 검정 → 회색으로 옅어짐 ─────────────
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var colGrad = new Gradient();
            colGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.1f, 0.1f, 0.1f), 0f),
                    new GradientColorKey(new Color(0.35f, 0.32f, 0.3f), 0.6f),
                    new GradientColorKey(new Color(0.55f, 0.52f, 0.50f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.85f, 0f),
                    new GradientAlphaKey(0.4f,  0.6f),
                    new GradientAlphaKey(0f,    1f)
                });
            col.color = new ParticleSystem.MinMaxGradient(colGrad);

            // ── Size over Lifetime ────────────────────────────────────────
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.25f), new Keyframe(0.25f, 1f), new Keyframe(1f, 2.8f)));

            // ── Rotation over Lifetime ────────────────────────────────────
            var rol = ps.rotationOverLifetime;
            rol.enabled = true;
            rol.z = new ParticleSystem.MinMaxCurve(-20f * Mathf.Deg2Rad, 20f * Mathf.Deg2Rad);

            // ── Noise ─────────────────────────────────────────────────────
            var noise = ps.noise;
            noise.enabled     = true;
            noise.strength    = new ParticleSystem.MinMaxCurve(0.25f);
            noise.frequency   = 0.5f;
            noise.scrollSpeed = new ParticleSystem.MinMaxCurve(0.08f);
            noise.damping     = true;

            // ── Renderer ─────────────────────────────────────────────────
            pr.renderMode   = ParticleSystemRenderMode.Billboard;
            pr.material     = mat;
            pr.sortingOrder = 1;

            SavePrefab(go, "VFX_ExhaustSmoke");
            Object.DestroyImmediate(go);
        }

        // ─────────────────────────────────────────────────────────────────
        private static void SavePrefab(GameObject go, string name)
        {
            string path = $"{OutputPath}/{name}.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path);
            Debug.Log($"[SmokeVFXBuilder] 저장: {path}");
        }
    }
}
#endif
