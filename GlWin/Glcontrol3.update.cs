using Camera3d;
using Common;
using System.Windows.Input;

namespace GlWindow
{
    public partial class GlControl3
    {
        // ==================================================================================
        //                              업데이트 메서드
        // ==================================================================================

        /// <summary>
        /// 매 프레임 업데이트
        /// </summary>
        public void Update(int deltaTime)
        {
            if (_camera == null)
            {
                _camera = new OrbitCamera("OrbitCamera001", 0, 0, 0, 10);
            }

            if (_camera.Width * _camera.Height == 0)
            {
                _camera?.Init(Width, Height);
            }

            // 키보드 입력 처리
            CheckKeyBoardToDo();

            // 카메라 업데이트
            if (_isEnableCameraMove)
            {
                _camera?.Update(deltaTime);
            }

            // 카메라 프레임 이동 검사 및 UBO 업데이트
            if (_camera.IsCameraFrameMoved)
            {
                _cameraUBO.UpdateViewProjMatrices(_camera.ViewMatrix, _camera.ProjectiveMatrix, _camera.Position, _camera.Time);
            }

            // 사용자 정의 업데이트 함수 실행
            _update(deltaTime, _width, _height, _camera);

            // 그리드 업데이트
            if (_isVisibleGrid)
            {
                _grid?.Update(deltaTime);
            }
        }

        /// <summary>
        /// 키보드 입력 검사 및 처리 (UI 모드에서는 카메라 이동 키를 막는다)
        /// </summary>
        private void CheckKeyBoardToDo()
        {
            if (_isUi2dMode) return;

            if (_camera is OrbitCamera)
            {
                OrbitCamera orbitCamera = (OrbitCamera)_camera;

                const float DIAGONAL = 0.70710678f;     // 비스듬히 갈 때 두 방향에 곱하는 값. 어느 쪽으로 가도 속도가 같다
                int forward = (Keyboard.IsKeyDown(Key.W) ? 1 : 0) - (Keyboard.IsKeyDown(Key.S) ? 1 : 0);
                int right = (Keyboard.IsKeyDown(Key.D) ? 1 : 0) - (Keyboard.IsKeyDown(Key.A) ? 1 : 0);
                float speed = Constants.CAMERA_MOVE_DELTA * (forward != 0 && right != 0 ? DIAGONAL : 1.0f);
                if (forward != 0) orbitCamera.GoForward(forward * speed);
                if (right != 0) orbitCamera.GoRight(right * speed);

                if (Keyboard.IsKeyDown(Key.E)) orbitCamera.GoUp(Constants.CAMERA_MOVE_DELTA);
                if (Keyboard.IsKeyDown(Key.Q)) orbitCamera.GoUp(-Constants.CAMERA_MOVE_DELTA);
            }
        }
    }
}