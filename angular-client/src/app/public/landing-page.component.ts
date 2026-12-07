import { Component } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiService } from '../core/api.service';
import { RouterLink } from '@angular/router';
import { MediaSettingsService, PortfolioItem } from '../core/media-settings.service';
import { environment } from '../../environments/environment';

@Component({
	standalone: true,
	selector: 'app-landing-page',
	imports: [CommonModule, ReactiveFormsModule, RouterLink],
	templateUrl: './landing-page.component.html',
})
export class LandingPageComponent {
	heroVideoUrl = 'assets/videos/video.mp4'
	heroVideoPlaybackRate = 0.3

	private readonly localAvatarUrl = 'assets/images/logo.jpeg'
	avatarImageUrl = `${environment.apiBaseUrl}/api/portfolio/avatar`
	submitState: 'idle' | 'success' | 'error' = 'idle'
	isSubmitting = false
	usingInstagram = false
	portfolio: PortfolioItem[] = this.buildPortfolio()

	form!: ReturnType<FormBuilder['group']>

	constructor(
		private api: ApiService,
		private fb: FormBuilder,
		private mediaSettings: MediaSettingsService
	) {
		const settings = this.mediaSettings.get()
		if (settings) {
			if (settings.avatarImageUrl && !this.isRemoteInstagramUrl(settings.avatarImageUrl))
				this.avatarImageUrl = settings.avatarImageUrl
			this.portfolio = settings.portfolio?.length ? settings.portfolio : this.portfolio
		}

		// A configured Instagram account replaces the built-in photos, including when the
		// filtered gallery is empty. A missing token or a failed request keeps those photos.
		this.api.getPortfolio().subscribe({
			next: response => {
				if (response.enabled) {
					this.portfolio = response.items ?? []
					this.usingInstagram = true
				}
			},
			error: () => { /* Preserve the built-in photos when the API is unavailable. */ }
		})

		this.form = this.fb.group({
			name: [
				'',
				[
					Validators.required,
					Validators.pattern(/^\s*[A-Za-z]+(?:[ '-][A-Za-z]+)+\s*$/),
				],
			],
			phoneNumber: ['', [Validators.required, Validators.pattern(/^\+?1?[\s.-]?(?:\([2-9]\d{2}\)|[2-9]\d{2})[\s.-]?\d{3}[\s.-]?\d{4}$/)]],
			timeline: ['', [Validators.required]],
			agreedToBookingPolicy: [false, [Validators.requiredTrue]],
		})
	}

	private buildPortfolio(): PortfolioItem[] {
		return Array.from({ length: 10 }, (_, index) => {
			const imageNumber = String(index + 1).padStart(2, '0')
			return {
				imageUrl: `assets/images/portfolio/tattoo-${imageNumber}.jpeg`,
				title: `Portfolio Piece ${index + 1}`,
				caption: 'Custom tattoo work by Wo Hu',
			}
		})
	}

	tileImage(item: PortfolioItem): string {
		const url = item.imageUrl ?? ''
		return url.startsWith('/') ? `${environment.apiBaseUrl}${url}` : url
	}

	isVideo(item: PortfolioItem): boolean {
		return item.mediaType === 'VIDEO' || !!item.isReel
	}

	metric(item: PortfolioItem): { kind: 'views' | 'likes'; label: string } | null {
		if (item.viewCount != null) return { kind: 'views', label: this.formatCount(item.viewCount) }
		if (item.likeCount != null) return { kind: 'likes', label: this.formatCount(item.likeCount) }
		return null
	}

	private formatCount(value: number): string {
		if (value >= 1_000_000) return this.compact(value / 1_000_000) + 'M'
		if (value >= 10_000) return this.compact(value / 1_000) + 'K'
		return value.toLocaleString('en-US')
	}

	private compact(value: number): string {
		const rounded = Math.round(value * 10) / 10
		return Number.isInteger(rounded) ? String(rounded) : rounded.toFixed(1)
	}

	onAvatarError(event: Event): void {
		const img = event.target as HTMLImageElement
		if (img.dataset['avatarFallback'] === '1') return
		img.dataset['avatarFallback'] = '1'
		img.src = this.localAvatarUrl
	}

	private isRemoteInstagramUrl(url: string): boolean {
		return /cdninstagram|fbcdn|scontent/i.test(url)
	}

	onImageError(event: Event): void {
		const img = event.target as HTMLImageElement
		if (img.dataset['fallback'] === '1') return
		img.dataset['fallback'] = '1'
		img.src = 'assets/images/logo.jpeg'
	}

	configureHeroVideo(event: Event): void {
		const video = event.target as HTMLVideoElement
		video.defaultMuted = true
		video.muted = true
		video.volume = 0
		video.playbackRate = this.heroVideoPlaybackRate
	}

	submit(): void {
		if (this.form.invalid || this.isSubmitting) return

		this.submitState = 'idle'
		this.isSubmitting = true

		this.api.submitConsultation(this.form.value).subscribe({
			next: () => {
				this.submitState = 'success'
				this.isSubmitting = false
				this.form.reset({ timeline: '', agreedToBookingPolicy: false })
			},
			error: () => {
				this.submitState = 'error'
				this.isSubmitting = false
			},
		})
	}
}
