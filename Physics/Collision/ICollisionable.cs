using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Physics.Collision
{
    interface ICollisionable
    {
        /// <summary>
        /// 강체의 모양에 따라 충돌 원형을 갱신한다.
        /// </summary>
        void CalculatePrimitive();
    }
}
