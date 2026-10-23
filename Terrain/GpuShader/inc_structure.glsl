//? #version 450 core

#ifndef INC_STRUCTURE_GLSL
#define INC_STRUCTURE_GLSL

vec4 CalculateStructureOutput(float z)
{
    uint  zBits = floatBitsToUint(z);
    uint  hBits = zBits & 0xFFFFE000u;
    float h     = uintBitsToFloat(hBits);
    float dzdx  = dFdxFine(z) * 64.0;
    float dzdy  = dFdyFine(z) * 64.0;
    return vec4(dzdx, dzdy, h, z - h);
}

#endif