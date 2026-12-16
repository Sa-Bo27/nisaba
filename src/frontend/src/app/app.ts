import { Component, inject } from '@angular/core';
import { Gate } from './layout/gate';
import { Shell } from './layout/shell';
import { SessionService } from './core/session/session.service';

@Component({
  selector: 'app-root',
  imports: [Shell, Gate],
  template: `
    @if (session.state() === 'ready') {
      <app-shell />
    } @else {
      <app-gate [state]="session.state()" />
    }
  `,
})
export class App {
  protected readonly session = inject(SessionService);
}
