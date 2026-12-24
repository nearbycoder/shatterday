using System;
using UnityEngine;

namespace Shatterday.Core
{
    [Serializable]
    public class Settings
    {
        public float lookSensitivity = 1f;
        public bool invertY;
        public float musicVolume = 0.7f;
        public float sfxVolume = 0.9f;
        public float voiceVolume = 1f;
        public bool subtitles = true;
        public bool reduceFlashing;
        public bool aimAssist = true;
        public bool cameraShake = true;
        public float textScale = 1f;
        public int quality = -1;          // -1 = auto
        public bool holdToMineToggle;      // accessibility: tap to start/stop mining
        public float touchButtonScale = 1f;
        public bool coachTips = true;      // first-days tips and Clover's pace advice

        const string Key = "shatterday.settings";
        static Settings _current;
        public static event Action Changed;

        public static Settings Current
        {
            get
            {
                if (_current != null) return _current;
                try
                {
                    var json = Web.On ? Web.LocalGet(Key) : PlayerPrefs.GetString(Key, "");
                    _current = string.IsNullOrEmpty(json) ? new Settings() : JsonUtility.FromJson<Settings>(json);
                }
                catch { _current = new Settings(); }
                return _current;
            }
        }

        public static void Save()
        {
            if (Web.On) Web.LocalSet(Key, JsonUtility.ToJson(Current));
            else { PlayerPrefs.SetString(Key, JsonUtility.ToJson(Current)); PlayerPrefs.Save(); }
            Changed?.Invoke();
        }
    }
}
