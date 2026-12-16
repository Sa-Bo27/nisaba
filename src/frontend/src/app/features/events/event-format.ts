import { CommitInfo, EventRecord, EventType } from './event.models';
import { I18nService } from '../../core/i18n/i18n.service';

const TONES: Record<EventType, string> = {
  FirstObserved: 'tone-baseline',
  NewCommit: 'tone-commit',
  BranchChanged: 'tone-branch',
  FileAdded: 'tone-added',
  FileModified: 'tone-modified',
  FileDeleted: 'tone-deleted',
  FileRenamed: 'tone-branch',
  FileUntracked: 'tone-neutral',
  FileConflicted: 'tone-conflict',
  FileReverted: 'tone-neutral',
  BecameClean: 'tone-clean',
  ProbeFailed: 'tone-failure',
};

/** Classe de couleur (styles.scss) d'un type d'événement. */
export function eventTone(type: EventType): string {
  return TONES[type];
}

export function shortSha(sha: string | null | undefined): string {
  return sha ? sha.slice(0, 7) : '—';
}

/**
 * Détail lisible dans la langue de l'interface. Le résumé enregistré par l'agent est en français :
 * on reconstruit le détail à partir des champs structurés plutôt que de l'afficher tel quel.
 */
export function eventDetail(event: EventRecord, i18n: I18nService): string {
  switch (event.type) {
    case 'FirstObserved':
      return i18n.t('eventDetail.baseline');
    case 'NewCommit': {
      // Sujet du commit le plus récent ; « sha → sha » seulement si l'agent n'a pas pu lire les commits.
      const latest = event.commits?.commits[0];
      return latest ? `${shortSha(latest.sha)} ${commitSubject(latest)}` : `${shortSha(event.beforeValue)} → ${shortSha(event.afterValue)}`;
    }
    case 'BranchChanged':
      return `${event.beforeValue ?? i18n.t('dashboard.detached')} → ${event.afterValue ?? i18n.t('dashboard.detached')}`;
    case 'FileRenamed':
      return `${event.beforeValue ?? '?'} → ${event.afterValue ?? event.filePath ?? '?'}`;
    case 'FileModified':
      // Statut inchangé (avant = après) : seule l'empreinte a bougé.
      return event.beforeValue && event.beforeValue === event.afterValue
        ? `${event.filePath} · ${i18n.t('eventDetail.rewritten')}`
        : (event.filePath ?? '');
    case 'BecameClean':
      return i18n.t('eventDetail.cleanTree');
    case 'ProbeFailed':
      return event.afterValue ?? event.summary;
    default:
      return event.filePath ?? event.summary;
  }
}

/** Première ligne du message. */
export function commitSubject(commit: CommitInfo): string {
  return commit.message.split('\n', 1)[0];
}

/** Corps du message, sans le sujet ni la ligne vide qui le suit ; vide s'il n'y en a pas. */
export function commitBody(commit: CommitInfo): string {
  const newline = commit.message.indexOf('\n');
  return newline < 0 ? '' : commit.message.slice(newline + 1).replace(/^\n+/, '');
}
