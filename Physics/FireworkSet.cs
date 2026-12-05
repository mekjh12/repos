using OpenGL;
using System.Collections.Generic;
using System.Linq;
using static Physics.Firework;
using static Physics.Firework.FireWorkRule;

namespace Physics
{
    public class FireworkSet
    {
        const int MAX_FIREWORKS = 1024;
        const int RULE_COUNT = 9;

        readonly Firework[] _fireworkList = new Firework[MAX_FIREWORKS];
        readonly FireWorkRule[] _fireWorkRules = new FireWorkRule[RULE_COUNT];
        int _nextFirework;

        /// <summary>
        /// 현재 살아 있는 불꽃 목록
        /// </summary>
        public IEnumerable<Firework> ActiveFireworks =>
            _fireworkList.Where(f => f != null && f.Type != 0);

        public void InitFireworkRules()
        {
            RegistryFirework(0, 1, 0.5f, 1.4f, new Vertex3f(-5, -5, 5), new Vertex3f(5, 5, 9), 0.1f, new Vertex2i[] { new Vertex2i(3, 5), new Vertex2i(5, 5) });
            RegistryFirework(1, 2, 0.5f, 2.0f, new Vertex3f(-5, -5, 10), new Vertex3f(5, 5, 20), 0.8f, new Vertex2i[] { new Vertex2i(4, 10) });
            RegistryFirework(2, 3, 0.5f, 1.5f, new Vertex3f(-5, -5, -5), new Vertex3f(5, 5, 5), 0.1f, null);
            RegistryFirework(3, 4, 0.25f, 0.5f, new Vertex3f(-20, -5, 5), new Vertex3f(20, 5, 5), 0.2f, null);
            RegistryFirework(4, 5, 0.5f, 1.0f, new Vertex3f(-20, -5, 2), new Vertex3f(20, 5, 18), 0.01f, new Vertex2i[] { new Vertex2i(3, 5) });
            RegistryFirework(5, 6, 3.0f, 5.0f, new Vertex3f(-5, -5, 5), new Vertex3f(5, 5, 10), 0.95f, null);
            RegistryFirework(6, 7, 4.0f, 5.0f, new Vertex3f(-5, -5, 50), new Vertex3f(5, 5, 60), 0.01f, new Vertex2i[] { new Vertex2i(8, 10) });
            RegistryFirework(7, 8, 0.25f, 0.5f, new Vertex3f(-1, -1, -1), new Vertex3f(1, 1, 1), 0.01f, null);
            RegistryFirework(8, 9, 3.0f, 5.0f, new Vertex3f(-15, -5, 10), new Vertex3f(15, 5, 15), 0.95f, null);
        }

        private void RegistryFirework(int index, uint type, float minAge, float maxAge,
            Vertex3f minVelocity, Vertex3f maxVelocity, float damping, Vertex2i[] payloads)
        {
            FireWorkRule rule = new FireWorkRule();
            rule.SetParameters(type, minAge, maxAge, minVelocity, maxVelocity, damping);

            if (payloads != null)
            {
                rule.Init((uint)payloads.Length);
                for (int i = 0; i < payloads.Length; i++)
                {
                    rule.Payloads[i].Set((uint)payloads[i].x, (uint)payloads[i].y);
                }
            }

            _fireWorkRules[index] = rule;
        }

        public void Create(uint type, Vertex3f start, Firework parent)
        {
            FireWorkRule rule = _fireWorkRules[(int)type - 1];

            if (_fireworkList[_nextFirework] == null)
            {
                _fireworkList[_nextFirework] = new Firework();
            }

            rule.Create(_fireworkList[_nextFirework], start, parent);
            _nextFirework = (_nextFirework + 1) % MAX_FIREWORKS;
        }

        public void Create(uint type, int number, Vertex3f start, Firework parent)
        {
            for (int i = 0; i < number; i++)
            {
                Create(type, start, parent);
            }
        }

        public void Update(float duration)
        {
            if (duration <= 0.0f) return;

            foreach (Firework firework in _fireworkList)
            {
                if (firework == null || firework.Type == 0) continue;
                if (!firework.Update(duration)) continue;

                // 수명이 다한 불꽃은 규칙에 따라 새 불꽃을 만든다.
                FireWorkRule rule = _fireWorkRules[firework.Type - 1];
                firework.Type = 0;

                for (int i = 0; i < rule.PayloadCount; i++)
                {
                    PayLoad payload = rule.Payloads[i];
                    Create(payload.Type, (int)payload.Count, Vertex3f.Zero, firework);
                }
            }
        }
    }
}