// =============================================================================
// DisplayEffect.fx  -  the display pass (A-04) and bloom (A-05)
//
// Since A-04 the scene target is RGBA16F and holds LINEAR RADIANCE: light values above
// 1.0 survive the object shaders instead of being clipped to display white before the
// tone curve ever sees them (D-325 measured that this backend grants the target, and
// what it costs). This pass is the only place the display curve runs:
//
//     linear Radiance  --curve-->  display  --2.2 gamma-->  _frameTarget
//
// and it runs before the 2D panels are drawn, so every panel pixel, every label and
// every swatch stays exactly the colour it was authored at. That is the whole reason
// this is a separate pass and not the SpriteBatch blit it replaced: the blit copied
// whatever the 3D pass had already tone mapped, so panels could never be independent
// of the curve.
//
// A-05 ADDED BLOOM AROUND THAT SAME QUAD. The chain is threshold -> half res -> three
// more halvings -> three additive upsamplings, all in explicit RGBA16F targets (D-329
// measured that this backend filters above white without clamping first, which is what
// makes a downsample of radiance legal here). DisplayBloom is a SEPARATE technique from
// Display on purpose: with the switch off the frame is drawn by the technique A-04 left,
// with no bloom texture bound, so "off" is the old picture by construction and not by a
// branch inside a shader nobody re-reads.
//
// One triangle-strip quad, one texture, point sampled 1:1 for the curve pass, so the copy
// is exact. The chain's passes sample linearly, because they are resampling.
// =============================================================================

#if OPENGL
#define SV_POSITION POSITION
#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0
#else
#define VS_SHADERMODEL vs_6_0
#define PS_SHADERMODEL ps_6_0
#endif

Texture2D SceneTexture : register(t0);
SamplerState SceneSampler : register(s0);   // point, clamp for the curve pass; linear for the chain

// A-05: the bloom chain's result at half resolution. Only DisplayBloom reads it.
Texture2D BloomTexture : register(t1);
SamplerState BloomSampler : register(s1);   // linear, clamp - the half-res halo is upsampled

// 0 Reinhard, 1 Khronos PBR Neutral. Same encoding as the object shaders used before A-04
// (D-323, D-324), set from ToneCurveDisplay.Curve every frame.
int ToneCurve;

// A-05. BloomThreshold is linear radiance: 1.0 is display white, so only emissive and
// specular light feeds the chain until somebody deliberately lowers it. BloomStrength is
// how much of the chain's result is added before the curve - 0 would be the unblloomed
// frame, and the switch uses the other technique for exactly that.
float BloomThreshold;
float BloomStrength;

// Source texel size, for the downsample's four taps. Set per pass by Game1.
float2 BloomTexel;

struct DisplayVsIn
{
    float4 Position : POSITION0;    // clip-space corner, already in -1..1
    float2 Uv : TEXCOORD0;
};

struct DisplayVsOut
{
    float4 Position : SV_POSITION;
    float2 Uv : TEXCOORD0;
};

DisplayVsOut VsDisplay(DisplayVsIn input)
{
    DisplayVsOut output;
    output.Position = input.Position;
    output.Uv = input.Uv;
    return output;
}

// The display curve, moved here verbatim from GltfEffect.fx (D-323 wrote it there).
//
// PBR Neutral is the Khronos reference implementation, verbatim: F90 = 0.04 is Fresnel at
// normal incidence for IoR 1.5, Ks = 0.8 - F90 is where highlight compression starts,
// Kd = 0.15 is how fast a compressed highlight desaturates. It exists to reproduce a
// baseColor as faithfully as an SDR display allows, which is why the sample viewer and the
// certified commerce sandbox default to it, and so does this viewer since D-324.
float3 ToneMapDisplay(float3 linearColor)
{
    if (ToneCurve == 1)
    {
        const float startCompression = 0.8f - 0.04f;
        const float desaturation = 0.15f;

        float3 color = max(linearColor, float3(0.0f, 0.0f, 0.0f));
        float x = min(color.r, min(color.g, color.b));
        float offset = x < 0.08f ? x - 6.25f * x * x : 0.04f;
        color -= offset;

        float peak = max(color.r, max(color.g, color.b));
        if (peak >= startCompression)
        {
            const float d = 1.0f - startCompression;
            float newPeak = 1.0f - d * d / (peak + d - startCompression);
            color *= newPeak / peak;
            float g = 1.0f - 1.0f / (desaturation * (peak - newPeak) + 1.0f);
            color = lerp(color, newPeak * float3(1.0f, 1.0f, 1.0f), g);
        }

        // Babylon's own shader saturates here for the same reason: the reference can return a
        // slightly negative channel from rounding, and pow() of one is NaN, not black.
        return pow(max(color, float3(0.0f, 0.0f, 0.0f)),
            float3(1.0f / 2.2f, 1.0f / 2.2f, 1.0f / 2.2f));
    }

    float3 curve = linearColor / (linearColor + float3(1.0f, 1.0f, 1.0f));
    return pow(abs(curve), float3(1.0f / 2.2f, 1.0f / 2.2f, 1.0f / 2.2f));
}

float4 PsDisplay(DisplayVsOut input) : SV_TARGET
{
    float3 radiance = SceneTexture.Sample(SceneSampler, input.Uv).rgb;
    // Alpha is coverage, not light: the frame this lands in is opaque, and a BLEND material
    // already reached the blend unit in the scene pass.
    return float4(ToneMapDisplay(radiance), 1.0f);
}

// -----------------------------------------------------------------------------
// A-05: the bloom chain
// -----------------------------------------------------------------------------

// Above the threshold keeps its own colour and loses the part below the threshold, so a
// highlight blooms in its own hue and a mid-tone contributes exactly nothing. Dividing by
// the luminance rather than subtracting per channel is what keeps a bright red from
// turning into a grey haze on its way through the chain.
float3 PrefilterBloom(float3 radiance)
{
    float luminance = dot(radiance, float3(0.2126f, 0.7152f, 0.0722f));
    float excess = max(luminance - BloomThreshold, 0.0f);
    float3 color = radiance * (excess / max(luminance, 1e-5f));

    // A mirror or glass highlight can be thousands of times display white. The coarse
    // bloom levels average blocks of scene pixels, so an unlimited highlight makes a
    // whole coarse texel clip to white and the halo looks like a square. Cap the peak
    // and scale the colour as a whole, so the halo keeps its hue and a round shape.
    const float peakCap = 8.0f;
    float peak = max(color.r, max(color.g, color.b));
    return color * min(1.0f, peakCap / max(peak, 1e-5f));
}

// The first level: scene texels that are light above the threshold, at half resolution.
float4 PsBloomPrefilter(DisplayVsOut input) : SV_TARGET
{
    float3 radiance = SceneTexture.Sample(SceneSampler, input.Uv).rgb;
    return float4(PrefilterBloom(radiance), 1.0f);
}

// Each further level is a 2x2 box average of the one above it, taken as four bilinear
// taps half a source texel from the centre so the sampler does the averaging.
float4 PsBloomDown(DisplayVsOut input) : SV_TARGET
{
    float2 halfTexel = BloomTexel * 0.5f;

    float3 color = SceneTexture.Sample(SceneSampler, input.Uv + float2(-halfTexel.x, -halfTexel.y)).rgb;
    color += SceneTexture.Sample(SceneSampler, input.Uv + float2(-halfTexel.x, halfTexel.y)).rgb;
    color += SceneTexture.Sample(SceneSampler, input.Uv + float2(halfTexel.x, -halfTexel.y)).rgb;
    color += SceneTexture.Sample(SceneSampler, input.Uv + float2(halfTexel.x, halfTexel.y)).rgb;

    return float4(color * 0.25f, 1.0f);
}

// One level up: the smaller level, sampled bilinearly by the larger target. Drawn with
// additive blending, so this pass adds the small halo onto the level already there instead
// of replacing it (Game1 sets BlendState.Additive for it).
float4 PsBloomUp(DisplayVsOut input) : SV_TARGET
{
    return float4(SceneTexture.Sample(SceneSampler, input.Uv).rgb, 1.0f);
}

// The composited frame: scene radiance plus the halo, then the same curve as Display. Adding
// before the curve is the point - the halo is light, and a bloom added after the curve would
// be a display-space blur of the picture, which is a different (and worse) operation.
float4 PsDisplayBloom(DisplayVsOut input) : SV_TARGET
{
    float3 radiance = SceneTexture.Sample(SceneSampler, input.Uv).rgb;
    float3 halo = BloomTexture.Sample(BloomSampler, input.Uv).rgb;
    return float4(ToneMapDisplay(radiance + halo * BloomStrength), 1.0f);
}

technique Display
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsDisplay();
        PixelShader = compile PS_SHADERMODEL PsDisplay();
    }
}

technique DisplayBloom
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsDisplay();
        PixelShader = compile PS_SHADERMODEL PsDisplayBloom();
    }
}

technique BloomPrefilter
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsDisplay();
        PixelShader = compile PS_SHADERMODEL PsBloomPrefilter();
    }
}

technique BloomDown
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsDisplay();
        PixelShader = compile PS_SHADERMODEL PsBloomDown();
    }
}

technique BloomUp
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsDisplay();
        PixelShader = compile PS_SHADERMODEL PsBloomUp();
    }
}
