using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Animations;
using HMUI;
using IPA.Utilities;
using Nya.Configuration;
using Nya.Entries;
using SiraUtil.Logging;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nya.Utils
{
    internal class ImageUtils
    {
        private Material? _uiRoundEdgeMaterial;

        // Latest image requested per ImageView, so a slower, older load can't overwrite a newer one
        private readonly Dictionary<ImageView, NyaImageInfo> _latestRequests = new Dictionary<ImageView, NyaImageInfo>();
        
        private readonly SiraLog _siraLog;
        private readonly PluginConfig _pluginConfig;

        public ImageUtils(SiraLog siraLog, PluginConfig pluginConfig)
        {
            _siraLog = siraLog;
            _pluginConfig = pluginConfig;
        }

        public Material UIRoundEdgeMaterial
        {
            get
            {
                if (_uiRoundEdgeMaterial is null)
                {
                    _uiRoundEdgeMaterial = Resources.FindObjectsOfTypeAll<Material>().Last(x => x.name == "UINoGlowRoundEdge");
                }

                return _uiRoundEdgeMaterial;
            }
        }
        
        public void SaveImageBytesToDisk(byte[] bytes, string fileName)
        {
            File.WriteAllBytes(Path.Combine(UnityGame.UserDataPath, "Nya", _pluginConfig.NsfwImages ? "nsfw" : "sfw", fileName), bytes);
        }
        
        /// <summary>
        /// Decodes <paramref name="imageInfo"/> and applies it to <paramref name="imageView"/>.
        /// Never throws: on failure a warning is logged and the previously displayed image is kept.
        /// <paramref name="callback"/> is always invoked (on success or failure) so callers' UI state can't get stuck.
        /// </summary>
        /// <returns>True if the image was applied.</returns>
        public async Task<bool> SetImageViewSprite(ImageView imageView, NyaImageInfo? imageInfo, Action? callback)
        {
            var success = false;
            try
            {
                success = await SetImageViewSpriteInternal(imageView, imageInfo);
            }
            catch (Exception e)
            {
                _siraLog.Warn($"Failed to load Nya image '{imageInfo?.ImageUrl ?? "<null>"}' " +
                              $"({imageInfo?.ImageBytes?.Length ?? 0} bytes), keeping previous image: {e.GetType().Name}: {e.Message}");
                _siraLog.Debug(e);
            }

            try
            {
                callback?.Invoke();
            }
            catch (Exception e)
            {
                _siraLog.Error(e);
            }

            return success;
        }

        private async Task<bool> SetImageViewSpriteInternal(ImageView imageView, NyaImageInfo? imageInfo)
        {
            if (imageView == null)
            {
                _siraLog.Warn("Tried to set a Nya image on a null or destroyed ImageView");
                return false;
            }

            if (imageInfo?.ImageBytes == null || imageInfo.ImageBytes.Length == 0)
            {
                _siraLog.Warn($"Nya image '{imageInfo?.ImageUrl ?? "<null>"}' has no data, keeping previous image");
                return false;
            }

            _latestRequests[imageView] = imageInfo;
            var imageName = imageView.name;
            _siraLog.Info($"{imageName} attempting to load sprite {imageInfo.GetFileName()}");

            // GIF logic taken from BSML's SetImageAsync
            // https://github.com/monkeymanboy/BeatSaberMarkupLanguage/blob/f51845a050f2133a33597202ade73aa102858bd2/BeatSaberMarkupLanguage/BeatSaberUI.cs#L478
            // Decode first, then swap, so a failed decode leaves the previous image untouched.
            if (imageInfo.IsAnimated())
            {
                var animationData = await AnimationLoader.ProcessGifAsync(imageInfo.ImageBytes);
                if (!IsCurrentRequest(imageView, imageInfo, imageName))
                {
                    return false;
                }

                if (imageView.TryGetComponent(out AnimationStateUpdater oldStateUpdater))
                {
                    Object.DestroyImmediate(oldStateUpdater);
                }

                var stateUpdater = imageView.gameObject.AddComponent<AnimationStateUpdater>();
                stateUpdater.Image = imageView;
                var controllerData = AnimationController.Instance.Register(imageInfo.ImageUrl, animationData);
                stateUpdater.ControllerData = controllerData;
            }
            else
            {
                var sprite = await Utilities.LoadSpriteAsync(imageInfo.ImageBytes);
                if (!IsCurrentRequest(imageView, imageInfo, imageName) || sprite == null)
                {
                    return false;
                }

                if (imageView.TryGetComponent(out AnimationStateUpdater oldStateUpdater))
                {
                    Object.DestroyImmediate(oldStateUpdater);
                }

                imageView.sprite = sprite;
            }

            _latestRequests.Remove(imageView);
            _siraLog.Info($"{imageName} sprite loaded: {imageInfo.GetFileName()}");
            return true;
        }

        private bool IsCurrentRequest(ImageView imageView, NyaImageInfo imageInfo, string imageName)
        {
            if (imageView == null)
            {
                _latestRequests.Remove(imageView!);
                return false;
            }

            if (_latestRequests.TryGetValue(imageView, out var latest) && !ReferenceEquals(latest, imageInfo))
            {
                _siraLog.Debug($"{imageName}: discarding {imageInfo.GetFileName()}, a newer image was requested");
                return false;
            }

            return true;
        }
    }
}