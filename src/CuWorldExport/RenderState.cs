using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace CuWorldExport
{
    // Rendering state a renderer needs to reproduce the picture without the game's assets:
    // the URP 2D falloff lookup texture, the post-processing profile in effect, the view
    // settings and full-screen pass parameters, and sprites the game only creates at run
    // time. Reads fields and Unity properties; Settings.Get is a dictionary lookup.
    internal static class RenderState
    {
        // Full-screen pass materials on PlayerCamera and the floats their shaders use.
        private static readonly (string Field, string[] Floats)[] ScreenPasses =
        {
            ("mainScreenPass", new[]
            {
                "_Pain", "_BloodAmount", "_Consciousness", "_Stamina", "_FrostAmount", "_OverheatAmount",
                "_BadFocusAmount", "_InsanityFX", "_BrightMult", "_LowOxyAmt", "_Dirtyness", "_SaturationMult",
                "_Brightness", "_PosterizeSteps", "_NightVisAmount",
            }),
            ("blurPass", new[] { "_BlurIntensity", "_HungerIntensity", "_DropletAmount", "_SicknessAmount", "_Insanity" }),
            ("damagePass", new[] { "_EyeDamage", "_BrainDamage", "_Bloodloss", "_RadAmount", "_Blind" }),
            ("bonusPass", new[] { "_Intensity", "_Distort", "_FlipScreen" }),
        };

        private static readonly string[] BoolSettings = { "pixelate", "darkerbackground", "bloom", "fullscreen" };
        private static readonly string[] FloatSettings = { "filmgrain", "brightness" };
        private static readonly string[] IntSettings = { "reswidth", "resheight" };

        // Sprites created at run time from Resources: CrystalGravity rings and CrystalSeptic rings.
        private static readonly (string Name, string Prefab, string Sprite)[] ExtraSprites =
        {
            ("crystalring", "Special/crystalring", null),
            ("crystalringmessy", null, "Sprites/crystalringmessy"),
        };

        internal static JObject Describe(ExportContext ctx)
        {
            return new JObject
            {
                ["falloff_lookup"] = Guard(ctx, "falloff_lookup", () => FalloffLookup(ctx)),
                ["post_processing"] = Guard(ctx, "post_processing", () => PostProcessing(ctx)),
                ["view"] = Guard(ctx, "view", View),
                ["screen_passes"] = Guard(ctx, "screen_passes", Passes),
                ["extra_sprites"] = Guard(ctx, "extra_sprites", () => Extra(ctx)),
            };
        }

        private static JToken Guard(ExportContext ctx, string part, Func<JToken> read)
        {
            try
            {
                return read() ?? JValue.CreateNull();
            }
            catch (Exception e)
            {
                ctx.Error("render:" + part, "RenderState", e);
                return JValue.CreateNull();
            }
        }

        private static ScriptableRendererData RendererData()
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null)
            {
                return null;
            }
            var list = AccessTools.Field(typeof(UniversalRenderPipelineAsset), "m_RendererDataList")?.GetValue(asset)
                as ScriptableRendererData[];
            return list != null && list.Length > 0 ? list[0] : null;
        }

        private static JToken FalloffLookup(ExportContext ctx)
        {
            var data = RendererData();
            if (data == null)
            {
                return null;
            }
            var type = data.GetType();
            var texture = (AccessTools.Property(type, "fallOffLookup")?.GetValue(data)
                ?? AccessTools.Field(type, "m_FallOffLookup")?.GetValue(data)) as Texture;
            return ctx.Textures.Ref(texture);
        }

        private static JToken PostProcessing(ExportContext ctx)
        {
            var volumes = Object.FindObjectsOfType<Volume>();
            var volume = volumes.FirstOrDefault(v => v.name == "ProcessVolume") ?? volumes.FirstOrDefault(v => v.isGlobal);
            if (volume == null)
            {
                return null;
            }
            // WorldGeneration.UpdateBiomePostProcess assigns volume.profile; reading .profile
            // without an instance would create one, so fall back to sharedProfile.
            var profile = volume.HasInstantiatedProfile() ? volume.profile : volume.sharedProfile;
            var components = new JObject();
            if (profile != null)
            {
                foreach (var component in profile.components)
                {
                    var parameters = new JObject();
                    foreach (var field in component.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (!typeof(VolumeParameter).IsAssignableFrom(field.FieldType))
                        {
                            continue;
                        }
                        var parameter = field.GetValue(component) as VolumeParameter;
                        if (parameter == null)
                        {
                            continue;
                        }
                        var value = parameter.GetType().GetProperty("value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(parameter);
                        parameters[field.Name] = new JObject
                        {
                            ["override"] = parameter.overrideState,
                            ["value"] = Value(value, ctx),
                        };
                    }
                    components[component.GetType().Name] = new JObject
                    {
                        ["active"] = component.active,
                        ["parameters"] = parameters,
                    };
                }
            }
            return new JObject
            {
                ["volume"] = volume.name,
                ["weight"] = volume.weight,
                ["profile"] = profile != null ? profile.name : null,
                ["shared_profile"] = volume.sharedProfile != null ? volume.sharedProfile.name : null,
                ["components"] = components,
            };
        }

        private static JToken Value(object value, ExportContext ctx)
        {
            switch (value)
            {
                case null:
                    return JValue.CreateNull();
                case float f:
                    return f;
                case int i:
                    return i;
                case bool b:
                    return b;
                case Color c:
                    return Json.C(c);
                case Vector2 v2:
                    return Json.V2(v2);
                case Vector3 v3:
                    return Json.V3(v3);
                case Vector4 v4:
                    return Json.V4(v4);
                case Enum e:
                    return e.ToString();
                case Texture t:
                    return new JObject { ["name"] = t.name, ["key"] = ctx.Textures.Ref(t) };
                default:
                    return value.ToString();
            }
        }

        private static JToken View()
        {
            var settings = new JObject();
            foreach (var name in BoolSettings)
            {
                settings[name] = Settings.Get<SettingBool>(name)?.value;
            }
            foreach (var name in FloatSettings)
            {
                settings[name] = Settings.Get<SettingFloat>(name)?.value;
            }
            foreach (var name in IntSettings)
            {
                settings[name] = Settings.Get<SettingInt>(name)?.value;
            }
            var result = new JObject
            {
                ["settings"] = settings,
                ["screen"] = Json.Arr(Screen.width, Screen.height),
                ["pixel_perfect"] = null,
            };
            var cam = PlayerCamera.main;
            var ppc = cam != null
                ? cam.GetComponents<Behaviour>().FirstOrDefault(b => b != null && b.GetType().Name == "PixelPerfectCamera")
                : null;
            if (ppc != null)
            {
                var type = ppc.GetType();
                result["pixel_perfect"] = new JObject
                {
                    ["enabled"] = ppc.enabled,
                    ["pixel_ratio"] = JToken.FromObject(AccessTools.Property(type, "pixelRatio")?.GetValue(ppc) ?? 0),
                    ["assets_ppu"] = JToken.FromObject(AccessTools.Property(type, "assetsPPU")?.GetValue(ppc) ?? 0),
                };
            }
            return result;
        }

        private static JToken Passes()
        {
            var cam = PlayerCamera.main;
            if (cam == null)
            {
                return null;
            }
            var result = new JObject();
            foreach (var (field, floats) in ScreenPasses)
            {
                var material = AccessTools.Field(typeof(PlayerCamera), field)?.GetValue(cam) as Material;
                if (material == null)
                {
                    result[field] = null;
                    continue;
                }
                var values = new JObject();
                foreach (var name in floats)
                {
                    if (material.HasProperty(name))
                    {
                        values[name] = material.GetFloat(name);
                    }
                }
                result[field] = new JObject
                {
                    ["material"] = material.name,
                    ["shader"] = material.shader != null ? material.shader.name : null,
                    ["floats"] = values,
                };
            }
            return result;
        }

        private static JToken Extra(ExportContext ctx)
        {
            var result = new JObject();
            foreach (var (name, prefab, spritePath) in ExtraSprites)
            {
                Sprite sprite = null;
                if (prefab != null)
                {
                    var go = Resources.Load<GameObject>(prefab);
                    var sr = go != null ? go.GetComponent<SpriteRenderer>() : null;
                    sprite = sr != null ? sr.sprite : null;
                }
                else
                {
                    sprite = Resources.Load<Sprite>(spritePath);
                }
                result[name] = sprite != null ? ctx.Sprites.Ref(sprite) : JValue.CreateNull();
            }
            return result;
        }
    }
}
