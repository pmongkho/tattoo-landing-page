import { ApiService, InstagramAdminItem } from '../core/api.service';
import { Component } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MediaSettings, MediaSettingsService, PortfolioItem } from '../core/media-settings.service';

@Component({
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './admin-media-manager.component.html'
})
export class AdminMediaManagerComponent {
  instagramItems: InstagramAdminItem[] = [];
  instagramMessage = '';
  instagramBusy = false;
  instagramConfigured = false;

  loadInstagram(): void {
    this.instagramBusy = true;
    this.instagramMessage = '';
    this.api.getInstagramMedia().subscribe({
      next: result => {
        this.instagramItems = result.items;
        this.instagramConfigured = result.configured;
        this.instagramMessage = result.configured ? 'Connected. Choose which posts to show.' : 'Set Instagram__AccessToken on the backend. For Facebook Login also set Instagram__Provider to facebook and Instagram__UserId, then restart.';
        this.instagramBusy = false;
      },
      error: error => this.instagramError(error)
    });
  }

  syncInstagram(): void {
    this.instagramBusy = true;
    this.api.syncInstagram().subscribe({
      next: () => this.loadInstagram(),
      error: error => this.instagramError(error)
    });
  }

  pinUrl = '';
  needsCover = false;
  coverFile: File | null = null;

  pinnedItems(): InstagramAdminItem[] {
    return this.instagramItems
      .filter(item => item.pinned)
      .sort((a, b) => a.displayOrder - b.displayOrder || a.id.localeCompare(b.id));
  }

  togglePin(item: InstagramAdminItem): void {
    if (item.pinned) {
      const others = this.instagramItems.filter(x => x.pinned && x.id !== item.id);
      item.displayOrder = others.reduce((max, x) => Math.max(max, x.displayOrder), -1) + 1;
    }
    this.saveInstagram(item);
  }

  unpin(item: InstagramAdminItem): void {
    item.pinned = false;
    this.saveInstagram(item);
  }

  movePin(index: number, delta: number): void {
    const list = this.pinnedItems();
    const next = index + delta;
    if (next < 0 || next >= list.length) return;
    const copy = list.slice();
    const [item] = copy.splice(index, 1);
    copy.splice(next, 0, item);
    copy.forEach((entry, position) => entry.displayOrder = position);
    this.instagramBusy = true;
    this.api.reorderInstagramPins(copy.map(entry => entry.id)).subscribe({
      next: () => { this.instagramBusy = false; this.instagramMessage = 'Pin order saved.'; },
      error: error => this.instagramError(error)
    });
  }

  onCoverSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.coverFile = input.files?.[0] ?? null;
  }

  submitPin(): void {
    const data = new FormData();
    data.append('permalink', this.pinUrl.trim());
    if (this.coverFile) data.append('cover', this.coverFile, this.coverFile.name);
    this.instagramBusy = true;
    this.api.pinInstagramPost(data).subscribe({
      next: () => {
        this.pinUrl = '';
        this.coverFile = null;
        this.needsCover = false;
        this.instagramMessage = 'Pinned to the homepage.';
        this.loadInstagram();
      },
      error: error => {
        if (error.status === 422) {
          this.instagramBusy = false;
          this.needsCover = true;
          this.instagramMessage = error.error?.detail || 'Instagram did not return this post. Upload a cover image.';
          return;
        }
        this.instagramError(error);
      }
    });
  }

  saveInstagram(item: InstagramAdminItem): void {
    this.instagramBusy = true;
    this.api.updateInstagramMedia(item).subscribe({
      next: () => { this.instagramBusy = false; this.instagramMessage = 'Saved for all visitors. Refresh the gallery to see changes.'; },
      error: error => this.instagramError(error)
    });
  }

  portraitChoice(item: InstagramAdminItem): string {
    if (item.portraitOverride === true) return 'yes'
    if (item.portraitOverride === false) return 'no'
    return 'auto'
  }

  setPortraitChoice(item: InstagramAdminItem, choice: string): void {
    item.portraitOverride = choice === 'yes' ? true : choice === 'no' ? false : null
  }

  private instagramError(error: { status: number; error?: { detail?: string } }): void {
    this.instagramBusy = false;
    this.instagramMessage = error.status === 401
      ? 'Your session expired. Log in again.'
      : error.error?.detail || 'Request failed. Check the backend connection and database migrations.';
  }

  sasUrl = '';
  selectedFile: File | null = null;
  uploadMessage = '';
  uploading = false;
  saved = false;

  draft: MediaSettings;

  constructor(private mediaSettings: MediaSettingsService, private api: ApiService) {
    this.draft = this.mediaSettings.get() ?? {
      profileImageUrl: '',
      avatarImageUrl: '',
      portfolio: []
    };
    this.loadInstagram();
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.selectedFile = input.files?.[0] ?? null;
  }

  async uploadToAzure(): Promise<void> {
    if (!this.selectedFile || !this.sasUrl) return;

    this.uploading = true;
    this.uploadMessage = '';

    const response = await fetch(this.sasUrl, {
      method: 'PUT',
      headers: {
        'x-ms-blob-type': 'BlockBlob',
        'Content-Type': this.selectedFile.type || 'application/octet-stream'
      },
      body: this.selectedFile
    });

    this.uploading = false;

    if (!response.ok) {
      this.uploadMessage = `Upload failed (${response.status}). Check SAS permissions (Write/Create).`;
      return;
    }

    const cleanBlobUrl = this.sasUrl.split('?')[0];
    this.uploadMessage = `Upload successful. Blob URL: ${cleanBlobUrl}`;
  }

  addItem(): void {
    const newItem: PortfolioItem = { imageUrl: '', title: '', caption: '' };
    this.draft.portfolio.push(newItem);
  }

  removeItem(index: number): void {
    this.draft.portfolio.splice(index, 1);
  }

  save(): void {
    this.mediaSettings.save(this.draft);
    this.saved = true;
  }
}
