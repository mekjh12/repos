using Common.Abstractions;
using Model3d;
using OpenGL;
using System;
using System.Collections.Generic;

namespace Animate
{
    public abstract partial class AnimActor<TAction> : IAnimActor where TAction : struct, Enum
    {
        protected TAction _prevMotion;
        protected TAction _curMotion;

        protected string _name; // 액터 이름
        protected AnimRig _aniRig; // 애니메이션 리그
        protected Animator _animator; // 애니메이터

        protected Action _updateBefore; // 업데이트 전 콜백
        protected Action _updateAfter; // 업데이트 후 콜백
        protected Transform _transform; // 트랜스폼
        protected Outfit _outfit; // 옷차림 (null = 리그의 모델을 그대로 그린다)

        // 아이템은 하나의 뼈대에 부착할 수 있는 텍스쳐 모델들이다.
        // 애니리그에 부착할 텍스쳐 모델 리스트(아이템으로 모자, 옷 등을 부착할 수 있다.)
        // 개선된 아이템 시스템: 아이템 이름을 키로 하고 ItemAttachment를 값으로 하는 딕셔너리
        Dictionary<string, ItemAttachment> _items;

        // 속성
        public string Name { get => _name; set => _name = value; }
        public AnimRig AniRig => _aniRig;
        public Animator Animator => _animator;

        /// <summary>이 액터의 옷차림. null 이면 리그의 모델을 그대로 그린다</summary>
        public Outfit Outfit { get => _outfit; set => _outfit = value; }

        /// <summary>멀리 있어 가벼운 모양으로 그리는가. 옷차림이 있을 때만 쓴다</summary>
        public bool IsFar { get; set; }

        /// <summary>
        /// `UpdateSeconds` 를 다른 캐릭터와 함께 여러 스레드에서 불러도 되는가. 기본은 안 된다
        /// > 뼈대(`AniRig`)는 같은 몸의 캐릭터가 함께 쓴다. 함께 쓰는 것을 고치지 않는 액터만 true 를 준다
        /// </summary>
        public virtual bool CanUpdateInParallel => false;

        public Transform Transform => _transform;
        public float MotionTime => _animator.MotionTime;
        public Motionable CurrentMotion => _animator.CurrentMotion;
        public Matrix4x4f[] AnimatedTransforms => _animator.AnimatedTransforms;
        public Matrix4x4f ModelMatrix => _transform.Matrix4x4f;

        // 추상 함수 - 제네릭 타입으로 수정
        public abstract TAction RandomAction { get; }
        public abstract void SetMotionImmediately(TAction action);
        public abstract void SetMotion(TAction action);
        public abstract void SetMotionOnce(TAction action);
        protected abstract string GetActionName(TAction action);

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="name">액터 이름</param>
        /// <param name="aniRig">애니메이션 리그</param>
        /// <param name="defaultAction">기본 액션</param>
        public AnimActor(string name, AnimRig aniRig, TAction defaultAction)
        {
            _name = name;
            _items = new Dictionary<string, ItemAttachment>();
            _items.Clear();

            _aniRig = aniRig;
            _animator = new Animator(aniRig.Armature.RootBone);
            _transform = new Transform();

            // 기본 액션으로 초기화
            _prevMotion = defaultAction;
            _curMotion = defaultAction;
        }

        /// <summary>
        /// 지정한 모션을 한 번만 실행하고 이전 모션으로 돌아온다
        /// > 재생이 끝난 자세에서 이전 모션으로 섞으며 돌아온다
        /// </summary>
        /// <param name="motionName">모션 이름</param>
        public void SetMotionOnce(string motionName)
        {
            Motionable curMotion = _aniRig.Motions.GetMotion(GetActionName(_curMotion));
            Motionable nextMotion = _aniRig.Motions.GetMotion(motionName);
            if (nextMotion == null) nextMotion = _aniRig.Motions.DefaultMotion;

            _animator.OnceFinished = () =>
            {
                _animator.SetMotion(curMotion);
                _animator.OnceFinished = null;
            };

            _animator.SetMotion(nextMotion);
            _animator.Play();
        }

        /// <summary>
        /// 모션을 전환한다
        /// - 이름을 찾지 못하면 기본 모션(`DefaultMotion`)으로 바꾼다
        /// - 기본 모션도 없으면 아무것도 하지 않는다
        /// </summary>
        /// <param name="motionName">모션 이름</param>
        /// <param name="transitionDuration">전환 시간 (초)</param>
        public void SetMotion(string motionName, float transitionDuration = 0.2f)
        {
            _animator.OnceFinished = null;

            Motionable motion = _aniRig.Motions.GetMotion(motionName);

            // 이름을 찾지 못하면 기본 모션으로 바꾼다
            if (motion == null) motion = _aniRig.Motions.DefaultMotion;
            if (motion == null) return;

            _animator.SetMotion(motion, transitionDuration);
            _animator.Play();
        }

        public void SetBlendMotionFactor(string name, float blendFactor)
        {
            BlendMotion blendMotion = (BlendMotion)_aniRig.GetMotion(name);
            blendMotion.SetBlendFactor(blendFactor);
        }

        /// <summary>
        /// 정수 밀리초로 애니메이션을 갱신한다 (옛 호출용)
        /// > 내부에서 `UpdateSeconds` 를 부른다
        /// ! 프레임 시간을 정수 ms 로 올림하면 시간이 실제보다 빠르게 흐른다. 새 코드는 `UpdateSeconds` 를 쓴다
        /// </summary>
        /// <param name="deltaTime">지난 시간 (밀리초)</param>
        public virtual void Update(int deltaTime)
        {
            UpdateSeconds(0.001f * deltaTime);
        }

        /// <summary>
        /// 초 단위로 애니메이션 행렬을 갱신한다
        /// 1. `updateBefore` 콜백을 부른다
        /// 2. 애니메이터를 갱신한다
        /// 3. `updateAfter` 콜백을 부른다
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        public virtual void UpdateSeconds(float duration)
        {

            // 애니메이션 업데이트 전에 호출할 수 있는 콜백 함수
            if (_updateBefore != null)
            {
                _updateBefore();
            }

            _animator.Update(duration);

            // 애니메이션 업데이트 후에 호출할 수 있는 콜백 함수
            if (_updateAfter != null)
            {
                _updateAfter();
            }

        }

        /// <summary>
        /// 렌더링을 수행한다.
        /// </summary>
        public virtual void Render(Camera camera, Matrix4x4f vp, AnimateShader ashader)
        {
            Gl.PolygonMode(MaterialFace.FrontAndBack, _polygonMode);
            Gl.Disable(EnableCap.CullFace);

            // 기본 모델 행렬
            Matrix4x4f finalModelMatrix = ModelMatrix;

            if (_renderingMode == RenderingMode.Animation)
            {
                List<TexturedModel> models = _aniRig.TexturedModels;
                List<Vertex4f> dyes = null;
                if (_outfit != null)
                {
                    models = IsFar ? _outfit.FarModels : _outfit.Models;
                    dyes = IsFar ? _outfit.FarDyes : _outfit.Dyes;
                }
                Renderer3d.RenderSkinning(ashader, finalModelMatrix, vp, models, _animator.AnimatedTransforms, dyes);
                //Renderer3d.RenderRigidBody(ashader, ModelMatrix, vp, _items.Values.ToList(),  _animator.RootTransforms);
            }
            else if (_renderingMode == RenderingMode.BoneWeight)
            {
                //Renderer.Render(boneWeightShader, _boneIndex, _transform.Matrix4x4f, entity, camera);
            }
            else if (_renderingMode == RenderingMode.Static)
            {
            }
            Gl.Enable(EnableCap.CullFace);
        }
    }
}