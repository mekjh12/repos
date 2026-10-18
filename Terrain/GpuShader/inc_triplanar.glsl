#ifndef INC_TRIPLANAR_GLSL
#define INC_TRIPLANAR_GLSL


vec4 GetTriplanar(sampler2D tex, vec3 p, vec3 n, float scale, vec3 cameraPos, float fadeDistance)
{
    vec3 w = pow(abs(n), vec3(4.0));
    w /= (w.x + w.y + w.z);

    float camDist = length(cameraPos - p);
    float fade    = clamp(camDist / fadeDistance, 0.0, 1.0);
    float s       = mix(scale, scale * 0.1, fade);

    return texture(tex, p.zy * s) * w.x
         + texture(tex, p.xz * s) * w.y
         + texture(tex, p.xy * s) * w.z;
}

#endif