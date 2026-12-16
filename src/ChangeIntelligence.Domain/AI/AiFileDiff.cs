using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ChangeIntelligence.Domain.AI
{
    public record AiFileDiff(string Path, string Patch, bool Truncated)
    {
        
    }
}