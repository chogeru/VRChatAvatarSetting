using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace VGC.Utilities.Editor
{
    /// <summary>
    /// 表情パーティクル表示用Preview画面を管理する
    /// </summary>
    public class FaceParticlePreviewSceneUtility : PreviewSceneUtility
    {
        private readonly List<Transform> _particleRoots = new List<Transform>();
        
        private readonly List<List<ParticleSystem>> _particleSystems = new List<List<ParticleSystem>>();

        private GameObject _targetAvatar;
        private VRCAvatarDescriptor _descriptor;
        private List<float> _defaultBlendShapeValues = new List<float>();
        private Vector3 _headPos;

        private double _previousTime;
        private readonly Vector2Int _textureSize;
        private int _selectParticleIndex = -1;

        public FaceParticlePreviewSceneUtility(Vector2Int? textureSize = null) : base(textureSize ?? new Vector2Int(300, 300))
        {
            _camera.farClipPlane = 10f;
            _camera.nearClipPlane = 0.001f;
            _camera.transform.position = new Vector3(0f, 0f, 0.6f);
            _camera.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            _camera.clearFlags = CameraClearFlags.Skybox;
            
            _previousTime = EditorApplication.timeSinceStartup;
            EditorApplication.update += Update;
        }

        public override void Cleanup()
        {
            EditorApplication.update -= Update;
            base.Cleanup();
        }

        /// <summary>
        /// アバターをプレビューシーンに配置します。
        /// </summary>
        /// <param name="avatar"></param>
        /// <param name="headPos"></param>
        public void SetAvatar(GameObject avatar, Vector3? headPos = null)
        {
            if(_targetAvatar)
            {
                Object.DestroyImmediate(_targetAvatar);
                _targetAvatar = null;
                _descriptor = null;
                _defaultBlendShapeValues.Clear();
            }

            VRCAvatarDescriptor descriptor = null;
            
            if (avatar)
            {
                descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            }
            else
            {
                return;
            }
            
            if (!descriptor)
            {
                Debug.LogWarning("Not Found VRCAvatarDescriptor");
                return;
            }
            
            _headPos = headPos ?? Vector3.zero;
            _targetAvatar = Object.Instantiate(avatar);
            _targetAvatar.transform.position = -_headPos;
            _descriptor = _targetAvatar.GetComponent<VRCAvatarDescriptor>();
            LoadDefaultBlendShapeValues();
            AddObject(_targetAvatar);
        }

        public void AddParticle(Transform particleRoot)
        {
            if (!particleRoot)
                return;

            if (_particleRoots.Contains(particleRoot))
                return;

            var particles = particleRoot.GetComponentsInChildren<ParticleSystem>();
            if (!particles.Any())
            {
                Debug.LogWarning($"Not Found Particle:{particleRoot.name}");
                return;
            }

            AddObject(particleRoot.gameObject);

            foreach (var particle in particles)
            {
                particle.Simulate(0f, true, true);
            }
            
            _particleRoots.Add(particleRoot);
            _particleSystems.Add(particles.ToList());
        }

        public void SelectFaceParticle(int index = -1)
        {
            _selectParticleIndex = index;
            for(int i = 0; i < _particleRoots.Count; i++)
            {
                _particleRoots[i].gameObject.SetActive(i == index);
                if (i == index)
                {
                    foreach (var particle in _particleSystems[i])
                    {
                        particle.Simulate(0f, true, true);
                    }
                }
            }
        }
        
        public void SelectFaceParticle(string particleRootName)
        {
            _selectParticleIndex = -1;
            for(int i = 0; i < _particleRoots.Count; i++)
            {
                bool isTarget = _particleRoots[i].gameObject.name == particleRootName;
                _particleRoots[i].gameObject.SetActive(isTarget);
                if (isTarget)
                {
                    foreach (var particle in _particleSystems[i])
                    {
                        particle.Simulate(0f, true, true);
                        _selectParticleIndex = i;
                    }
                }
            }
        }

        public void SetFaceAnimation(AnimationClip clip)
        {
            if(!_targetAvatar)
                return;
            
            Mesh faceMesh = null;
            SkinnedMeshRenderer faceMeshRenderer = _descriptor.VisemeSkinnedMesh;

            if (faceMeshRenderer)
            {
                faceMesh = faceMeshRenderer.sharedMesh;
            }

            if (faceMesh)
            {
                var relativePath = VGCLib.GetRelativePath(_descriptor, faceMeshRenderer.gameObject);
                // Keyを検索
                for (int i = 0; i < faceMesh.blendShapeCount; i++)
                {
                    if (clip)
                    {
                        var faceBlendShapeName = faceMesh.GetBlendShapeName(i);
                        foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                        {
                            if (binding.path != relativePath)
                                continue;

                            if (binding.type != typeof(SkinnedMeshRenderer))
                                continue;

                            if (binding.propertyName == $"blendShape.{faceBlendShapeName}")
                            {
                                // keyの値を取得するためのカーブ
                                AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, binding);
                                faceMeshRenderer.SetBlendShapeWeight(i,
                                    curve.keys.Length != 0 ? curve.keys[0].value : 0f);
                                break;
                            }
                        }
                    }
                    else
                    {
                        faceMeshRenderer.SetBlendShapeWeight(i, _defaultBlendShapeValues[i]);
                    }
                }
            }
        }

        private void LoadDefaultBlendShapeValues()
        {
            _defaultBlendShapeValues.Clear();
            
            if(!_descriptor)
                return;
            
            Mesh faceMesh = null;
            SkinnedMeshRenderer faceMeshRenderer = _descriptor.VisemeSkinnedMesh;

            if (faceMeshRenderer)
            {
                faceMesh = faceMeshRenderer.sharedMesh;
            }

            if (faceMesh)
            {
                for (int i = 0; i < faceMesh.blendShapeCount; i++)
                {
                    _defaultBlendShapeValues.Add(faceMeshRenderer.GetBlendShapeWeight(i));
                }
            }
        }

        private void Update()
        {
            double time = EditorApplication.timeSinceStartup;
            float deltaTime = (float)(time - _previousTime);
            _previousTime = time;
            if (0 <= _selectParticleIndex)
            {
                foreach (var particle in _particleSystems[_selectParticleIndex])
                {
                    particle.Simulate(deltaTime, true, false);
                }
            }
        }
    }
}
