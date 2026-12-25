using MenouStore.License;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // Fanbox supporter gate shared with the other Meno Tools (com.menoustore.license). "default" is the common product id,
    // so a machine already unlocked for Color Variant Applier etc. needs no new password.
    // Not gated on purpose: the FBX AssetPostprocessor, so assets generated earlier keep importing correctly.
    static class LyricLicense
    {
        const string ProductId = "default";

        // Menu entries: opens the common auth window and returns false when not authenticated.
        public static bool Require()
        {
            if (LicenseAuth.IsAuthenticated(ProductId)) return true;
            LicenseAuth.OpenAuthWindow(ProductId);
            return false;
        }

        // First line of every OnGUI: also covers windows restored from a saved layout. Returns true when the window must draw nothing else.
        public static bool DrawGate()
        {
            if (LicenseAuth.IsAuthenticated(ProductId)) return false;
            EditorGUILayout.HelpBox("認証が必要です。FANBOX支援者向けのパスワードで認証すると、この画面をそのまま使えます。", MessageType.Warning);
            if (GUILayout.Button("認証する")) LicenseAuth.OpenAuthWindow(ProductId);
            return true;
        }
    }
}
