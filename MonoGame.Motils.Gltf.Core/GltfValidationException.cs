using System;
using System.Collections.Generic;

namespace MonoGame.Motils.Gltf.Core
{
    // Thrown by save when the document has validation errors. The destination file is not touched.
    public sealed class GltfValidationException : InvalidOperationException
    {
        public IReadOnlyList<GltfValidationIssue> Issues { get; }

        public GltfValidationException(IReadOnlyList<GltfValidationIssue> issues)
            : base("The document has validation errors:\n" + string.Join("\n", issues))
        {
            Issues = issues;
        }
    }
}
