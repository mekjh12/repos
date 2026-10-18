bool IsAABBVisible(mat4 viewProj, vec3 bMin, vec3 bMax)
{
    int outCode[6];
    outCode[0]=0; outCode[1]=0; outCode[2]=0;
    outCode[3]=0; outCode[4]=0; outCode[5]=0;

    for (int i = 0; i < 8; i++)
    {
        vec4 p = viewProj * vec4(
            (i & 1) != 0 ? bMax.x : bMin.x,
            (i & 2) != 0 ? bMax.y : bMin.y,
            (i & 4) != 0 ? bMax.z : bMin.z, 1.0);
        if (p.x < -p.w) outCode[0]++;
        if (p.x >  p.w) outCode[1]++;
        if (p.y < -p.w) outCode[2]++;
        if (p.y >  p.w) outCode[3]++;
        if (p.z < -p.w) outCode[4]++;
        if (p.z >  p.w) outCode[5]++;
    }
    for (int i = 0; i < 6; i++)
        if (outCode[i] == 8) return false;
    return true;
}
