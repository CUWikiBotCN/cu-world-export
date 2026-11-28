using System;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;

namespace CuWorldExport
{
    // Serialises known Unity components. Uses shared materials only:
    // Renderer.material would instantiate a new material.
    internal static class ComponentWriter
    {
        internal static JObject Sorting(int layerId, int order)
        {
            return new JObject
            {
                ["layer"] = SortingLayer.IDToName(layerId),
                ["layer_id"] = layerId,
                ["layer_value"] = SortingLayer.GetLayerValueFromID(layerId),
                ["order"] = order,
            };
        }

        internal static JObject Sorting(Renderer r) => Sorting(r.sortingLayerID, r.sortingOrder);

        // Returns false when the component has no special handling.
        internal static bool Write(Component c, JObject o, ExportContext ctx)
        {
            if (c is Behaviour behaviour)
            {
                o["enabled"] = behaviour.enabled;
            }
            else if (c is Renderer renderer)
            {
                o["enabled"] = renderer.enabled;
            }
            else if (c is Collider2D collider)
            {
                o["enabled"] = collider.enabled;
            }

            switch (c)
            {
                case SpriteRenderer sr:
                    o["sprite"] = ctx.Sprites.Ref(sr.sprite);
                    o["color"] = Json.C(sr.color);
                    o["flip_x"] = sr.flipX;
                    o["flip_y"] = sr.flipY;
                    o["draw_mode"] = sr.drawMode.ToString();
                    o["size"] = Json.V2(sr.size);
                    o["tile_mode"] = sr.tileMode.ToString();
                    o["mask_interaction"] = sr.maskInteraction.ToString();
                    o["sorting"] = Sorting(sr);
                    o["material"] = ctx.Materials.Ref(sr.sharedMaterial);
                    o["bounds"] = Json.Bounds(sr.bounds);
                    return true;
                case LineRenderer lr:
                    var points = new Vector3[lr.positionCount];
                    lr.GetPositions(points);
                    var arr = new JArray();
                    foreach (var p in points)
                    {
                        arr.Add(Json.V3(p));
                    }
                    o["use_world_space"] = lr.useWorldSpace;
                    o["positions"] = arr;
                    o["loop"] = lr.loop;
                    o["start_width"] = lr.startWidth;
                    o["end_width"] = lr.endWidth;
                    o["width_multiplier"] = lr.widthMultiplier;
                    o["start_color"] = Json.C(lr.startColor);
                    o["end_color"] = Json.C(lr.endColor);
                    o["material"] = ctx.Materials.Ref(lr.sharedMaterial);
                    o["sorting"] = Sorting(lr);
                    o["texture_mode"] = lr.textureMode.ToString();
                    o["main_texture"] = lr.sharedMaterial != null ? ctx.Textures.Ref(lr.sharedMaterial.mainTexture) : JValue.CreateNull();
                    return true;
                case TilemapRenderer _:
                    // Written with its Tilemap record.
                    return true;
                case ParticleSystemRenderer _:
                    // Written with its ParticleSystem.
                    return true;
                case Renderer r when r is TrailRenderer || r is MeshRenderer:
                    o["material"] = ctx.Materials.Ref(r.sharedMaterial);
                    o["sorting"] = Sorting(r);
                    o["bounds"] = Json.Bounds(r.bounds);
                    return true;
                case ParticleSystem ps:
                    var main = ps.main;
                    o["particle_count"] = ps.particleCount;
                    o["max_particles"] = main.maxParticles;
                    o["is_playing"] = ps.isPlaying;
                    o["start_color"] = MinMaxColor(main.startColor);
                    o["start_size"] = main.startSize.constant;
                    var psr = ps.GetComponent<ParticleSystemRenderer>();
                    if (psr != null)
                    {
                        o["material"] = ctx.Materials.Ref(psr.sharedMaterial);
                        o["sorting"] = Sorting(psr);
                        o["render_mode"] = psr.renderMode.ToString();
                    }
                    return true;
                case Light2D light:
                    o["light_type"] = light.lightType.ToString();
                    o["color"] = Json.C(light.color);
                    o["intensity"] = light.intensity;
                    o["inner_radius"] = light.pointLightInnerRadius;
                    o["outer_radius"] = light.pointLightOuterRadius;
                    o["inner_angle"] = light.pointLightInnerAngle;
                    o["outer_angle"] = light.pointLightOuterAngle;
                    o["falloff_intensity"] = light.falloffIntensity;
                    o["sorting_layers"] = LightSortingLayers(light);
                    o["overlap_operation"] = light.overlapOperation.ToString();
                    o["light_order"] = light.lightOrder;
                    o["blend_style"] = light.blendStyleIndex;
                    o["volume_intensity"] = light.volumeIntensity;
                    o["volume_enabled"] = light.volumeIntensityEnabled;
                    o["cookie_sprite"] = ctx.Sprites.Ref(light.lightCookieSprite);
                    o["shadows_enabled"] = light.shadowsEnabled;
                    o["shadow_intensity"] = light.shadowIntensity;
                    return true;
                case TMP_Text text:
                    o["text"] = text.text;
                    o["color"] = Json.C(text.color);
                    o["font_size"] = text.fontSize;
                    return true;
                case Rigidbody2D rb:
                    o["body_type"] = rb.bodyType.ToString();
                    o["simulated"] = rb.simulated;
                    o["velocity"] = Json.V2(rb.velocity);
                    o["angular_velocity"] = rb.angularVelocity;
                    o["sleeping"] = rb.IsSleeping();
                    o["mass"] = rb.mass;
                    o["gravity_scale"] = rb.gravityScale;
                    return true;
                case Collider2D col:
                    o["is_trigger"] = col.isTrigger;
                    o["bounds"] = Json.Bounds(col.bounds);
                    return true;
                case Animator animator:
                    o["controller"] = animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.name : null;
                    o["speed"] = animator.speed;
                    return true;
                case Camera cam:
                    o["orthographic_size"] = cam.orthographicSize;
                    return true;
                case Tilemap _:
                    return true;
            }
            return false;
        }

        private static JToken MinMaxColor(ParticleSystem.MinMaxGradient g)
        {
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Color:
                    return Json.C(g.color);
                case ParticleSystemGradientMode.TwoColors:
                    return new JObject { ["min"] = Json.C(g.colorMin), ["max"] = Json.C(g.colorMax) };
                default:
                    return new JObject { ["mode"] = g.mode.ToString() };
            }
        }

        private static JToken LightSortingLayers(Light2D light)
        {
            try
            {
                var field = typeof(Light2D).GetField("m_ApplyToSortingLayers",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (field?.GetValue(light) is int[] ids)
                {
                    return new JArray(ids);
                }
            }
            catch (Exception)
            {
                // Field name differs between URP versions; the value is optional.
            }
            return JValue.CreateNull();
        }
    }
}
