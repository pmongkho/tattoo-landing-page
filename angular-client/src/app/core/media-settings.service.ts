import { Injectable } from '@angular/core';

export type PortfolioItem = {
  id?: string;
  mediaUrl?: string;
  mediaType?: string;
  isReel?: boolean;
  permalink?: string;
  pinned?: boolean;
  likeCount?: number | null;
  viewCount?: number | null;
  imageUrl?: string | null;
  title: string;
  caption: string;
};

export type MediaSettings = {
  profileImageUrl: string;
  avatarImageUrl: string;
  portfolio: PortfolioItem[];
};

@Injectable({ providedIn: 'root' })
export class MediaSettingsService {
  private readonly key = 'wohu_media_settings_v1';

  get(): MediaSettings | null {
    const raw = localStorage.getItem(this.key);
    if (!raw) return null;

    try {
      const parsed = JSON.parse(raw) as Partial<MediaSettings> & {
        freshPortfolio?: PortfolioItem[];
        healedPortfolio?: PortfolioItem[];
      };

      const migratedPortfolio = parsed.portfolio
        ?? [ ...(parsed.freshPortfolio ?? []), ...(parsed.healedPortfolio ?? []) ];

      return {
        profileImageUrl: parsed.profileImageUrl ?? '',
        avatarImageUrl: parsed.avatarImageUrl ?? '',
        portfolio: migratedPortfolio
      };
    } catch {
      return null;
    }
  }

  save(settings: MediaSettings): void {
    localStorage.setItem(this.key, JSON.stringify(settings));
  }
}
