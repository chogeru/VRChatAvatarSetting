using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;

// ver 0.0.4
// Copyright (c) 2022 TKSP

// 名前空間の定義
namespace VGC.Utilities.Runtime
{
    [ExecuteAlways]
    [RequireComponent(typeof(Camera))]
    public sealed class BlendShapeCapture : MonoBehaviour
    {
        int _maxIndex;
        int _currentIndex;

        Camera _camera;

        bool _isStartCapture;

        List<Texture2D> _textureList;

        SkinnedMeshRenderer _faceMeshRenderer;
        Mesh _targetMesh;

        private Vector2Int _textureSize = Vector2Int.zero;

        /// <summary>
        /// 終了時のコールバック登録用変数
        /// </summary>
        public UnityAction<List<Texture2D>> CompleteHandler;

        /// <summary>
        /// 処理中かを返す
        /// </summary>
        /// <returns>処理中の場合true</returns>
        public bool isProcessing()
        {
            return _isStartCapture;
        }

        private void Awake()
        {
            _camera = GetComponent<Camera>();
        }

        public void StartCapture(SkinnedMeshRenderer targetMeshRenderer, Vector2Int textureSize)
        {
            if (_isStartCapture || !targetMeshRenderer)
                return;

            _faceMeshRenderer = targetMeshRenderer;
            _targetMesh = _faceMeshRenderer.sharedMesh;

            _textureSize = textureSize;

            _maxIndex = _targetMesh.blendShapeCount;
            _textureList = new List<Texture2D>(_maxIndex);

            if (_maxIndex == 0)
            {
                CompleteCapture();
                return;
            }

            _currentIndex = 0;

            for(int i = 0; i < _maxIndex;i++)
            {
                _faceMeshRenderer.SetBlendShapeWeight(i, 0);
            }

            // 最初の表情設定
            _faceMeshRenderer.SetBlendShapeWeight(_currentIndex, _targetMesh.GetBlendShapeFrameWeight(_currentIndex, 0));
            _isStartCapture = true;

        }

        public void CancelCapture()
        {
            _isStartCapture = false;
#if UNITY_EDITOR
            EditorUtility.ClearProgressBar();
#endif
        }

        private void CompleteCapture()
        {
            _isStartCapture = false;
#if UNITY_EDITOR
            EditorUtility.ClearProgressBar();
#endif
            CompleteHandler.Invoke(_textureList);
        }

        public void NextRendering()
        {
            if (!_isStartCapture)
                return;

            _textureList.Add(new Texture2D(_textureSize.x, _textureSize.y, TextureFormat.RGB24, false));

            CaptureTextureFromCamera(_textureList[_currentIndex], _camera);

            // 次の表情設定
            _faceMeshRenderer.SetBlendShapeWeight(_currentIndex, 0);
            _currentIndex++;
#if UNITY_EDITOR
            EditorUtility.DisplayProgressBar(
                "Rendering Progress:", _currentIndex + "/" + _maxIndex,
                (_currentIndex + 1) / (float)(_maxIndex + 1));
#endif
            // 終了判定
            if (_currentIndex == _maxIndex)
            {
                CompleteCapture();
                return;
            }

            _faceMeshRenderer.SetBlendShapeWeight(_currentIndex, _targetMesh.GetBlendShapeFrameWeight(_currentIndex, 0));
        }

        /// <summary>
        /// カメラの映像をテクスチャに描画する。Static化してもいいかも
        /// </summary>
        /// <param name="targetTexture">対象のテクスチャ</param>
        /// <param name="camera">対象のカメラ</param>
        private void CaptureTextureFromCamera(Texture2D targetTexture, Camera camera)
        {
            var renderTexture = new RenderTexture(targetTexture.width, targetTexture.height, 24);
            var prevCameraTargetTexture = camera.targetTexture;
            var prevCameraNearClipPlane = camera.nearClipPlane;
            var prevCameraAspect = camera.aspect;
            try
            {
                camera.targetTexture = renderTexture;
                camera.nearClipPlane = 0.01f;
                camera.aspect = (float)renderTexture.width / renderTexture.height;
                // renderTextureにカメラの映像を描画
                camera.Render();
            }
            finally
            {
                // 元に戻す
                camera.targetTexture = prevCameraTargetTexture;
                camera.nearClipPlane = prevCameraNearClipPlane;
                camera.aspect = prevCameraAspect;
            }

            // テクスチャに描画
            RenderTexture.active = renderTexture;
            targetTexture.ReadPixels(new Rect(0, 0, renderTexture.width, renderTexture.height), 0, 0);
            targetTexture.Apply();
            RenderTexture.active = null;
            renderTexture.Release();
            DestroyImmediate(renderTexture);
        }
    }
}