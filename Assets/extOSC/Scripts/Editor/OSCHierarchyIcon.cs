/* Copyright (c) 2020 ExT (V.Sigalkin) */

using UnityEditor;
using UnityEngine;

using extOSC.Core;

namespace extOSC.Editor
{
	[InitializeOnLoad]
	public static class OSCHierarchyIcon
	{
		#region Constructor Methods

		static OSCHierarchyIcon()
		{
			EditorApplication.hierarchyWindowItemByEntityIdOnGUI += DrawHierarchyIcon;
		}

		#endregion

		#region Private Methods

		private static void DrawHierarchyIcon(EntityId entityId, Rect selectionRect)
		{
			if (OSCEditorTextures.IronWall == null) return;

			var gameObject = EditorUtility.EntityIdToObject(entityId) as GameObject;
			if (gameObject == null) return;

			var oscBase = gameObject.GetComponent<OSCBase>();
			if (oscBase == null) return;

			var rect = new Rect(selectionRect.x + selectionRect.width - 18f, selectionRect.y, 16f, 16f);
			GUI.DrawTexture(rect, OSCEditorTextures.IronWallSmall);
		}

		#endregion
	}
}