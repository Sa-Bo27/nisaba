import { Component, computed, input, model, output } from '@angular/core';
import { TranslatePipe } from '../../core/i18n/i18n.service';
import { RecipientSuggestion, isValidEmail, splitAddresses } from './digest.models';

/**
 * Saisie des destinataires en « puces » (À / Cc) : Entrée, virgule, point-virgule ou collage d'une liste.
 * Les adresses déjà utilisées pour ces dépôts sont proposées ; chacune peut être oubliée.
 */
@Component({
  selector: 'app-recipient-input',
  imports: [TranslatePipe],
  template: `
    @for (field of fields; track field.key) {
      <div class="row">
        <span class="label">{{ field.label | t }}</span>
        <div class="chips field" (click)="focus(input)">
          @for (address of field.value(); track address) {
            <span class="chip" [class.invalid]="!valid(address)">
              {{ address }}
              <button type="button" class="remove" [attr.aria-label]="'reports.removeRecipient' | t: { address }" (click)="remove(field.key, address)">×</button>
            </span>
          }
          <input
            #input
            type="email"
            [attr.aria-label]="field.label | t"
            [placeholder]="field.value().length === 0 ? ('reports.recipientPlaceholder' | t) : ''"
            (keydown)="onKey($event, field.key, input)"
            (blur)="commit(field.key, input)"
            (paste)="onPaste($event, field.key, input)"
          />
        </div>
      </div>
    }
    @if (invalid().length > 0) {
      <p class="error" role="alert">{{ 'reports.invalidRecipients' | t: { addresses: invalid().join(', ') } }}</p>
    }
    @if (available().length > 0) {
      <div class="suggestions">
        <span class="muted">{{ 'reports.suggestions' | t }}</span>
        @for (suggestion of available(); track suggestion.id) {
          <span class="suggestion">
            <button type="button" class="add" (click)="add('to', suggestion.address)">{{ suggestion.address }}</button>
            <button type="button" class="forget" [attr.aria-label]="'reports.forgetRecipient' | t: { address: suggestion.address }" (click)="forget.emit(suggestion)">×</button>
          </span>
        }
      </div>
    }
  `,
  styles: `
    :host { display: grid; gap: 12px; }
    .row { display: grid; grid-template-columns: 44px 1fr; align-items: center; gap: 10px; }
    .label { color: var(--text-muted); font-size: var(--fs-md); }
    .chips { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; cursor: text; min-height: 44px; padding: 6px 10px; }
    .chip {
      display: inline-flex; align-items: center; gap: 4px; padding: 3px 6px 3px 12px; border-radius: var(--radius-pill); font-size: var(--fs-md);
      background: color-mix(in srgb, var(--cyan) 14%, transparent); border: 1px solid color-mix(in srgb, var(--cyan) 35%, transparent);
      &.invalid {
        background: color-mix(in srgb, var(--danger) 16%, transparent);
        border-color: color-mix(in srgb, var(--danger) 50%, transparent);
      }
    }
    .remove, .forget { padding: 0 6px; border: none; background: transparent; color: var(--text-muted); line-height: 1.4; &:hover:not(:disabled) { color: var(--text); box-shadow: none; } }
    input { flex: 1 1 160px; min-width: 120px; border: none; background: transparent; color: var(--text); font: inherit; outline: none; }
    .error { margin: 0; color: var(--danger); font-size: var(--fs-md); }
    .suggestions { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; font-size: var(--fs-md); }
    .suggestion { display: inline-flex; align-items: center; border: 1px solid var(--glass-border); border-radius: var(--radius-pill); }
    .add { border: none; background: transparent; padding: 4px 6px 4px 12px; font-size: var(--fs-md); &:hover:not(:disabled) { box-shadow: none; color: var(--cyan); } }
  `,
})
export class RecipientInput {
  readonly to = model<string[]>([]);
  readonly cc = model<string[]>([]);
  readonly suggestions = input<RecipientSuggestion[]>([]);
  readonly forget = output<RecipientSuggestion>();

  protected readonly fields = [
    { key: 'to' as const, label: 'reports.to', value: this.to },
    { key: 'cc' as const, label: 'reports.cc', value: this.cc },
  ];

  protected readonly invalid = computed(() => [...this.to(), ...this.cc()].filter((a) => !isValidEmail(a)));

  protected readonly available = computed(() => {
    const used = new Set([...this.to(), ...this.cc()].map((a) => a.toLowerCase()));
    return this.suggestions().filter((s) => !used.has(s.address.toLowerCase())).slice(0, 12);
  });

  protected valid(address: string): boolean {
    return isValidEmail(address);
  }

  protected focus(element: HTMLInputElement): void {
    element.focus();
  }

  add(key: 'to' | 'cc', ...addresses: string[]): void {
    const target = key === 'to' ? this.to : this.cc;
    const all = new Set([...this.to(), ...this.cc()].map((a) => a.toLowerCase()));
    const fresh = addresses.filter((a) => {
      const lower = a.toLowerCase();
      if (all.has(lower)) return false;
      all.add(lower);
      return true;
    });
    if (fresh.length > 0) {
      target.update((list) => [...list, ...fresh]);
    }
  }

  protected remove(key: 'to' | 'cc', address: string): void {
    (key === 'to' ? this.to : this.cc).update((list) => list.filter((a) => a !== address));
  }

  protected onKey(event: KeyboardEvent, key: 'to' | 'cc', element: HTMLInputElement): void {
    if (event.key === 'Enter' || event.key === ',' || event.key === ';') {
      event.preventDefault();
      this.commit(key, element);
    } else if (event.key === 'Backspace' && element.value === '') {
      const list = key === 'to' ? this.to() : this.cc();
      if (list.length > 0) this.remove(key, list[list.length - 1]);
    }
  }

  protected onPaste(event: ClipboardEvent, key: 'to' | 'cc', element: HTMLInputElement): void {
    const text = event.clipboardData?.getData('text') ?? '';
    if (/[\s,;]/.test(text.trim())) {
      event.preventDefault();
      this.add(key, ...splitAddresses(text));
      element.value = '';
    }
  }

  commit(key: 'to' | 'cc', element: HTMLInputElement): void {
    const addresses = splitAddresses(element.value);
    element.value = '';
    this.add(key, ...addresses);
  }
}
