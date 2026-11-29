using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed class GameDetection
    {
        public GameProfile Profile;

        public int RendererPid;

        public long RendererCreation;

        public string RendererName;

        public string RendererPath;

        public bool RendererForeground;

        public bool RendererCandidateSelected;

        public bool RendererUserSelected;

        public bool RendererLearnable;

        public bool RendererLinkedToEntry;

        public bool RendererSafetyOnly;

        public bool RequiresGpuConfirm;

        public long RendererGpuProofExpiresMs;

        internal bool RendererPresentConfirmed;

        // 画面提交采集用不了时只凭 GPU 入场 只给本局 不写记录 不改游戏库
        internal bool RendererGpuOnlyConfirmed;

        internal RendererFileStamp RendererPresentProofFile;

        internal double RendererPresentProofGpu;

        public int RendererMatchRank;

        public readonly HashSet<string> FamilyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public readonly HashSet<int> FamilyPids = new HashSet<int>();

        public string Evidence;
    }
}
