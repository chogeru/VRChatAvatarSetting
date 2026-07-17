using System;
using System.Collections.Generic;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VGC.Utilities.Editor
{
    /// <summary>
    /// プレビューシーン一つ分
    /// </summary>
    public class PreviewSceneUtility
    {
        // プレビュー
        protected Scene _scene;
        protected Camera _camera;
        protected RenderTexture _renderTexture;
        protected List<Light> _lights = new List<Light>();

        /// <summary>
        /// プレビューシーン
        /// </summary>
        public Scene Scene => _scene;

        /// <summary>
        /// カメラ
        /// </summary>
        public Camera Camera => _camera;

        /// <summary>
        /// ライト
        /// </summary>
        public List<Light> Lights => _lights;
        
        /// <summary>
        /// コンストラクタ
        /// </summary>
        /// <param name="textureSize">テクスチャサイズ</param>
        /// <param name="depth">深度</param>
        public PreviewSceneUtility(Vector2Int textureSize, int depth = 24)
        {
            _renderTexture = new RenderTexture(textureSize.x, textureSize.y, depth);
            CreatePreviewScene();
        }

        /// <summary>
        /// 最後に必ず呼んで下さい。
        /// </summary>
        public virtual void Cleanup()
        {
            // シーンを閉じる
            if (_scene.IsValid())
            {
                EditorSceneManager.ClosePreviewScene(_scene);

            }
            
            // レンダーテクスチャの開放
            if (_renderTexture)
            {
                _renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(_renderTexture);
                _renderTexture = (RenderTexture) null;
            }
        }

        /// <summary>
        /// プレビューシーンを開く
        /// </summary>
        private void CreatePreviewScene()
        {
            // シーン作成
            _scene = EditorSceneManager.NewPreviewScene();

            // カメラ追加
            var cameraObject = new GameObject();
            
            // プレビューに移動
            _camera = cameraObject.AddComponent<Camera>();
            // gameSceneに映さない
            _camera.enabled = false;
            _camera.scene = _scene;
            _camera.cameraType = CameraType.Preview;
            EditorSceneManager.MoveGameObjectToScene(cameraObject, _scene);

            // ライト追加
            var lightObject = new GameObject("Directional Light");
            lightObject.transform.SetPositionAndRotation(
                Vector3.zero,
                Quaternion.Euler(60f, 45f, 0f)
            );
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.shadows = LightShadows.Soft;
            light.lightmapBakeType = LightmapBakeType.Realtime;
            _lights.Add(light);
            EditorSceneManager.MoveGameObjectToScene(lightObject, _scene);
        }
        
        /// <summary>
        /// オブジェクトを追加する
        /// </summary>
        /// <param name="targetObject">追加するオブジェクト</param>
        public void AddObject(GameObject targetObject)
        {
            if (!targetObject)
                return;
            
            EditorSceneManager.MoveGameObjectToScene(targetObject, _scene);
        }
        
        public Texture RendererPreviewScene()
        {
            if (_camera)
            {
                try
                {
                    _camera.targetTexture = _renderTexture;
                    _camera.aspect = (float)_renderTexture.width / _renderTexture.height;
                    // renderTextureにカメラの映像を描画
                    var currentRT = RenderTexture.active;
                    RenderTexture.active = _camera.targetTexture;
                    _camera.Render();
                    RenderTexture.active = currentRT;
                }
                catch (Exception e)
                {
                    Debug.LogError(e);
                }
            }
            return _renderTexture;
        }
    }
}