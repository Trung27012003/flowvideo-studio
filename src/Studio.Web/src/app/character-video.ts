import { Component, input, output, signal, effect, OnDestroy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { ProfileSnapshot, ProfileContent } from './creative-workspace';
@Component({
  selector: 'app-character-video',
  imports: [FormsModule],
  template: ` <section class="character-panel" aria-label="Video AI theo nhân vật">
    <header>
      <div>
        <h2>Một prompt → video với nhân vật của bạn</h2>
        <p>
          Chọn ảnh nhân vật, mô tả câu chuyện. Ứng dụng tự chia cảnh, gửi ảnh tham chiếu cho từng
          cảnh, tạo giọng, phụ đề và ghép MP4.
        </p>
      </div>
      <button (click)="manageProfiles.emit()">Thêm / sửa ảnh nhân vật</button>
    </header>
    @if (error()) {
      <p class="error" role="alert">{{ error() }}</p>
    }
    @if (!enabled()) {
      <p class="note">
        Máy chủ chưa kết nối đủ dịch vụ AI. Cần OpenAI để viết kịch bản/giọng và Gemini để tạo
        video. Các thao tác AI có thể phát sinh phí.
      </p>
    }
    <div class="characters">
      @for (p of profiles(); track p.id) {
        <label class="person"
          ><input
            type="checkbox"
            [checked]="chosen().includes(p.id)"
            (change)="toggle(p.id)"
            [disabled]="busy() || (!chosen().includes(p.id) && chosen().length >= 2)"
            [attr.aria-label]="'Chọn nhân vật ' + p.content.name" /><b
            >{{ p.content.name }} · v{{ p.version }}</b
          ><small>{{ images(p.content).length }} / 3 ảnh tham chiếu</small>
          <div class="photos">
            @for (id of images(p.content); track id) {
              <img [src]="'/api/assets/' + id + '/file'" alt="Ảnh tham chiếu" loading="lazy" />
            }</div
        ></label>
      } @empty {
        <p>
          Chưa có hồ sơ nhân vật. Bấm Thêm / sửa ảnh nhân vật, tải 1–3 ảnh cho mỗi người rồi lưu hồ
          sơ.
        </p>
      }
    </div>
    <button (click)="reloadProfiles()" [disabled]="busy()">Tải lại danh sách nhân vật</button>
    <fieldset [disabled]="busy()">
      <label
        >Mô tả video muốn tạo<textarea
          aria-label="Mô tả video nhân vật"
          maxlength="2500"
          rows="4"
          [(ngModel)]="prompt"
          placeholder="An mặc áo vàng và Bình mặc áo xanh cùng khám phá Đà Lạt. Giữ diện mạo theo ảnh, phong cách điện ảnh, lời dẫn tiếng Việt…"
        ></textarea>
      </label>
      <div class="options">
        <label
          >Số cảnh<input
            aria-label="Số cảnh nhân vật"
            type="number"
            min="1"
            max="5"
            [(ngModel)]="sceneCount" /></label
        ><label
          >Giây mỗi cảnh<input
            aria-label="Giây mỗi cảnh nhân vật"
            type="number"
            min="3"
            max="15"
            [(ngModel)]="seconds" /></label
        ><label
          >Khung hình<select [(ngModel)]="ratio">
            <option value="9:16">Dọc</option>
            <option value="16:9">Ngang</option>
          </select></label
        ><label
          >Giọng đọc<select [(ngModel)]="voice">
            @for (v of voices; track v) {
              <option [value]="v">{{ v }}</option>
            }
          </select></label
        >
      </div>
      <label class="check"
        ><input type="checkbox" [(ngModel)]="speech" />Tạo lời dẫn và lồng tiếng</label
      ><label class="check"
        ><input type="checkbox" [(ngModel)]="review" />Dừng để tôi duyệt kịch bản trước khi tạo
        video</label
      >
      <p class="note">
        Tối đa 2 nhân vật, 3 ảnh/người, tổng 6 ảnh và 20 MiB; từng ảnh tối đa 10 MiB. Mỗi cảnh nhận
        ảnh của nhân vật được phân vai trong kịch bản, từ bộ ảnh chụp tại lúc bắt đầu. AI vẫn có thể
        sai mặt, trang phục hoặc tráo người; chưa có nhận diện khuôn mặt và tự tạo lại cảnh lỗi.
      </p>
      <div class="actions">
        <button (click)="quote()" [disabled]="!valid()">Kiểm tra lượt và dự toán</button
        ><button class="primary" (click)="start()" [disabled]="!enabled() || !valid()">
          Tạo video với nhân vật
        </button>
      </div>
    </fieldset>
    @if (estimate(); as e) {
      <p class="note" role="status">
        {{ e.storyCalls }} lượt phân cảnh · {{ e.videoCalls }} video · tối đa
        {{ e.speechCalls }} lượt giọng · {{ e.referenceImages }} ảnh tham chiếu. Dự toán:
        {{ e.budget.estimatedUsd === null ? 'Chưa biết giá' : e.budget.estimatedUsd + ' USD' }}.
        {{
          e.budget.enabled
            ? e.budget.allowed
              ? 'Đủ ngân sách'
              : 'Đang bị chặn bởi ngân sách'
            : 'Chưa bật chặn ngân sách'
        }}. Giữ trước tối đa {{ e.maxSpeechCharacters }} ký tự TTS; chưa phải hóa đơn thực tế.
      </p>
    }
    <h3>Lịch sử video nhân vật</h3>
    <button (click)="reloadHistory()" [disabled]="busy()">Tải lại trạng thái video</button>
    @for (r of runs(); track r.id) {
      <article>
        <h4>{{ status(r.status) }}</h4>
        <p>{{ r.message }}</p>
        <small>{{ r.request.prompt }}</small>
        @if (r.document; as doc) {
          <details>
            <summary>Xem kịch bản và bộ ảnh đã chụp</summary>
            @for (p of r.profiles; track p.id) {
              <b>{{ p.content.name }} v{{ p.version }}</b>
              <div class="photos">
                @for (id of images(p.content); track id) {
                  <img
                    [src]="'/api/assets/' + id + '/file'"
                    alt="Ảnh nhân vật đã chụp"
                    loading="lazy"
                  />
                }
              </div>
            }
            @for (s of doc.scenes; track s.id) {
              <p>
                <b>{{ s.title }}</b> · {{ s.duration }} giây<br />{{ s.narration }}<br /><small>{{
                  castNames(s)
                }}</small>
              </p>
            }
          </details>
        }
        <div class="actions">
          @if (r.status === 'Review') {
            <button class="primary" (click)="action(r.id, 'approve')" [disabled]="busy()">
              Duyệt và tạo các cảnh
            </button>
          }
          @if (active(r.status)) {
            <button (click)="action(r.id, 'cancel')" [disabled]="busy()">Hủy video nhân vật</button>
          }
          @if (r.status === 'Succeeded' && r.renderId) {
            <button (click)="openVideo.emit(r.renderId)">Xem video nhân vật</button
            ><a class="primary download" [href]="'/api/jobs/' + r.renderId + '/download'"
              >Tải video nhân vật MP4</a
            >
          }
        </div>
      </article>
    }
  </section>`,
  styles: [
    `
      :host {
        display: block;
        margin-bottom: 24px;
      }
      .character-panel {
        background: #fff;
        border: 1px solid #dbe3ee;
        border-radius: 14px;
        padding: 24px;
      }
      header {
        display: flex;
        gap: 16px;
        align-items: start;
        justify-content: space-between;
      }
      header p {
        max-width: 780px;
        color: #526277;
      }
      fieldset {
        border: 0;
        padding: 0;
        min-width: 0;
      }
      label {
        display: flex;
        flex-direction: column;
        gap: 6px;
        margin: 12px 0;
      }
      textarea {
        width: 100%;
        font: inherit;
      }
      .options {
        display: grid;
        grid-template-columns: repeat(4, minmax(0, 1fr));
        gap: 12px;
      }
      input,
      select {
        min-width: 0;
        width: 100%;
      }
      .check {
        flex-direction: row;
        align-items: center;
        gap: 10px;
      }
      .check input,
      .person input {
        width: 20px;
      }
      .characters {
        display: grid;
        grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr));
        gap: 12px;
      }
      .person {
        border: 1px solid #dbe3ee;
        border-radius: 10px;
        padding: 12px;
      }
      .person:has(input:checked) {
        border-color: #2563eb;
        background: #eff6ff;
      }
      .photos {
        display: flex;
        gap: 8px;
        flex-wrap: wrap;
        margin: 8px 0;
      }
      .photos img {
        width: 64px;
        height: 64px;
        object-fit: cover;
        border-radius: 8px;
      }
      .actions {
        display: flex;
        flex-wrap: wrap;
        gap: 12px;
        margin: 16px 0;
      }
      .note {
        background: #f1f5f9;
        color: #526277;
        border-radius: 8px;
        padding: 12px;
      }
      .error {
        color: #be123c;
      }
      article {
        border-top: 1px solid #dbe3ee;
        padding: 16px 0;
      }
      h4 {
        margin: 0 0 8px;
      }
      small {
        overflow-wrap: anywhere;
      }
      @media (max-width: 650px) {
        .character-panel {
          padding: 16px;
        }
        header {
          flex-direction: column;
        }
        .options {
          grid-template-columns: 1fr 1fr;
        }
        .actions > * {
          width: 100%;
        }
      }
    `,
  ],
})
export class CharacterVideo implements OnDestroy {
  projectId = input('');
  enabled = input(false);
  manageProfiles = output<void>();
  openVideo = output<string>();
  profiles = signal<ProfileSnapshot[]>([]);
  chosen = signal<string[]>([]);
  runs = signal<any[]>([]);
  busy = signal(false);
  error = signal('');
  estimate = signal<any>(null);
  prompt = '';
  sceneCount = 3;
  seconds = 5;
  ratio = '9:16';
  speech = true;
  voice = 'alloy';
  review = false;
  voices = ['alloy', 'ash', 'ballad', 'coral', 'echo', 'fable', 'nova', 'onyx', 'sage', 'shimmer'];
  private timer: ReturnType<typeof setTimeout> | null = null;
  private pending: { signature: string; id: string } | null = null;
  constructor() {
    effect(() => {
      const id = this.projectId();
      if (this.timer) clearTimeout(this.timer);
      this.runs.set([]);
      this.profiles.set([]);
      this.chosen.set([]);
      this.estimate.set(null);
      this.error.set('');
      this.pending = null;
      if (id) {
        void this.reloadProfiles();
        void this.refresh(id);
      }
    });
  }
  ngOnDestroy() {
    if (this.timer) clearTimeout(this.timer);
    this.timer = null;
    this.destroyed = true;
  }
  private destroyed = false;
  castNames(scene: any) {
    return (
      (scene.continuity?.characters ?? []).map((p: ProfileSnapshot) => p.content.name).join(', ') ||
      'Không có nhân vật đã chọn'
    );
  }
  images(c: ProfileContent) {
    return [
      ...new Set([c.referenceId, ...(c.referenceIds ?? [])].filter((id): id is string => !!id)),
    ];
  }
  toggle(id: string) {
    this.chosen.update((ids) =>
      ids.includes(id) ? ids.filter((x) => x !== id) : [...ids, id].slice(0, 2),
    );
    this.estimate.set(null);
  }
  valid() {
    return (
      !!this.projectId() &&
      this.prompt.trim().length > 0 &&
      this.prompt.length <= 2500 &&
      this.chosen().length > 0 &&
      this.chosen().every((id) =>
        this.profiles().some((p) => p.id === id && this.images(p.content).length > 0),
      ) &&
      Number.isInteger(this.sceneCount) &&
      this.sceneCount >= 1 &&
      this.sceneCount <= 5 &&
      Number.isInteger(this.seconds) &&
      this.seconds >= 3 &&
      this.seconds <= 15
    );
  }
  private async api(path: string, body?: unknown) {
    const res = await fetch(
      '/api' + path,
      body === undefined
        ? { signal: AbortSignal.timeout(30000) }
        : {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(body),
            signal: AbortSignal.timeout(30000),
          },
    );
    let data: any = {};
    try {
      data = await res.json();
    } catch {}
    if (!res.ok)
      throw new Error(data.error || data.detail || 'Yêu cầu thất bại (' + res.status + ')');
    return data;
  }
  reloadHistory() {
    void this.refresh(this.projectId());
  }
  async reloadProfiles() {
    const id = this.projectId();
    try {
      const rows = await this.api('/projects/' + id + '/profiles');
      if (id === this.projectId() && !this.destroyed)
        this.profiles.set(rows.filter((p: ProfileSnapshot) => p.kind === 'character'));
    } catch (e) {
      if (id === this.projectId()) this.error.set(String(e));
    }
  }
  private async refresh(id: string) {
    try {
      const rows = await this.api('/projects/' + id + '/character-videos');
      if (id === this.projectId() && !this.destroyed) {
        this.runs.set(rows);
        if (this.timer) clearTimeout(this.timer);
        if (rows.some((r: any) => ['Queued', 'Planning', 'Producing'].includes(r.status)))
          this.timer = setTimeout(() => void this.refresh(id), 2500);
      }
    } catch (e) {
      if (id === this.projectId() && !this.destroyed) {
        this.error.set(String(e));
        this.timer = setTimeout(() => void this.refresh(id), 5000);
      }
    }
  }
  private request() {
    const body = {
      prompt: this.prompt.trim(),
      characterIds: this.chosen(),
      sceneCount: this.sceneCount,
      seconds: this.seconds,
      ratio: this.ratio,
      speech: this.speech,
      voice: this.voice,
      reviewPlan: this.review,
    };
    const signature = JSON.stringify(body);
    if (!this.pending || this.pending.signature !== signature)
      this.pending = { signature, id: crypto.randomUUID() };
    return { requestId: this.pending.id, ...body };
  }
  private async run(action: () => Promise<void>) {
    if (this.busy()) return;
    const id = this.projectId();
    this.busy.set(true);
    this.error.set('');
    try {
      await action();
    } catch (e) {
      if (id === this.projectId()) this.error.set(e instanceof Error ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
  async quote() {
    const id = this.projectId(),
      req = this.request();
    await this.run(async () => {
      const result = await this.api('/projects/' + id + '/character-videos/quote', req);
      if (id === this.projectId()) this.estimate.set(result);
    });
  }
  async start() {
    const id = this.projectId(),
      req = this.request();
    await this.run(async () => {
      await this.api('/projects/' + id + '/character-videos', req);
      if (id === this.projectId()) {
        this.pending = null;
        this.estimate.set(null);
        await this.refresh(id);
      }
    });
  }
  async action(runId: string, action: string) {
    const id = this.projectId();
    await this.run(async () => {
      await this.api('/projects/' + id + '/character-videos/' + runId + '/' + action, {});
      if (id === this.projectId()) await this.refresh(id);
    });
  }
  active(status: string) {
    return ['Queued', 'Planning', 'Review', 'Producing'].includes(status);
  }
  status(s: string) {
    return (
      (
        {
          Queued: 'Đang chờ',
          Planning: 'Đang viết kịch bản',
          Review: 'Chờ bạn duyệt',
          Producing: 'Đang tạo video',
          Succeeded: 'Hoàn tất',
          Failed: 'Không hoàn tất',
          Unknown: 'Chưa rõ kết quả',
          Canceled: 'Đã hủy',
        } as Record<string, string>
      )[s] ?? s
    );
  }
}
