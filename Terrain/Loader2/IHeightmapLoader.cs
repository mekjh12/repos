using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Terrain.Loader2
{
    public interface IHeightmapLoader
    {
        float[] GetCpuData(int x, int y);
        bool IsTileMissing(int x, int y);
    }
}
