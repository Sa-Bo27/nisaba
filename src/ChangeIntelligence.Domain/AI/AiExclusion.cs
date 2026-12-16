using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ChangeIntelligence.Domain.AI
{
    public record AiExclusion(string Path, AiExclusionReason Reason)
    {
        
    }

    public enum AiExclusionReason
    {
        Sensitive, 
        Binary, 
        TooLarge,
        BudgetExceeded,
        // Fichier non suivi : l'agent ne lit jamais lui-même le contenu des fichiers.
        Untracked

    }
}