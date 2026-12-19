using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Effekseer.Data
{
	public class NodeRoot : NodeBase
	{
		private Value.Path path;

		internal NodeRoot()
			: base(null)
		{
			path = new Value.Path(null, new MultiLanguageString("EffekseerParticleFilter"), false);
			Name.SetValueDirectly("Root");
		}

		public Value.Path GetPath()
		{
			return path;
		}

		// Detached scene for measuring the background with the same camera and post effects.
		public static NodeRoot EmptyPreview() => new NodeRoot();

		// Build a detached sprite without adding commands to the document history.
		public static NodeRoot MaterialPreview(string materialPath, float size)
		{
			var root = new NodeRoot();
			root.SetFullPath(System.IO.Path.ChangeExtension(materialPath, ".efkefc"));
			var node = new Node(root);
			root.Children.Internal.Add(node);
			node.DrawingValues.Type.SetValueDirectly(RendererValues.ParamaterType.Sprite);
			node.RendererCommonValues.Material.SetValueDirectly(RendererCommonValues.MaterialType.File);
			node.RendererCommonValues.MaterialFile.Path.SetAbsolutePathDirectly(materialPath);
			node.ScalingValues.Fixed.Scale.X.SetValueDirectly(size);
			node.ScalingValues.Fixed.Scale.Y.SetValueDirectly(size);
			return root;
		}

		public string GetFullPath()
		{
			return path.GetAbsolutePath();
		}

		public void SetFullPath(string fullpath)
		{
			path.SetAbsolutePathDirectly(fullpath);
		}
	}
}
