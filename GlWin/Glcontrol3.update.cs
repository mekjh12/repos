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

                if (Keyboard.IsKeyDown(Key.W)) orbitCamera.GoForward(Constants.CAMERA_MOVE_DELTA);
                if (Keyboard.IsKeyDown(Key.S)) orbitCamera.GoForward(-Constants.CAMERA_MOVE_DELTA);
                if (Keyboard.IsKeyDown(Key.D)) orbitCamera.GoRight(Constants.CAMERA_MOVE_DELTA);
                if (Keyboard.IsKeyDown(Key.A)) orbitCamera.GoRight(-Constants.CAMERA_MOVE_DELTA);

                if (Keyboard.IsKeyDown(Key.E)) orbitCamera.GoUp(Constants.CAMERA_MOVE_DELTA);
                if (Keyboard.IsKeyDown(Key.Q)) orbitCamera.GoUp(-Constants.CAMERA_MOVE_DELTA);
            }
        }
    }
}