import { Component } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiService } from '../core/api.service';
import { RouterLink } from '@angular/router';
import { MediaSettingsService } from '../core/media-settings.service';
import { environment } from '../../environments/environment';
import { TattooPortfolioComponent } from './tattoo-portfolio.component';

@Component({
	standalone: true,
	selector: 'app-landing-page',
	imports: [CommonModule, ReactiveFormsModule, RouterLink, TattooPortfolioComponent],
	templateUrl: './landing-page.component.html',
})
export class LandingPageComponent {
	heroVideoUrl = 'assets/videos/video.mp4'
	heroVideoPlaybackRate = 0.3

	private readonly localAvatarUrl = 'assets/images/logo.jpeg'
	avatarImageUrl = `${environment.apiBaseUrl}/api/portfolio/avatar`
	submitState: 'idle' | 'success' | 'error' = 'idle'
	isSubmitting = false

	form!: ReturnType<FormBuilder['group']>

	constructor(
		private api: ApiService,
		private fb: FormBuilder,
		private mediaSettings: MediaSettingsService
	) {
		const settings = this.mediaSettings.get()
		if (settings?.avatarImageUrl && !this.isRemoteInstagramUrl(settings.avatarImageUrl))
			this.avatarImageUrl = settings.avatarImageUrl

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

	onAvatarError(event: Event): void {
		const img = event.target as HTMLImageElement
		if (img.dataset['avatarFallback'] === '1') return
		img.dataset['avatarFallback'] = '1'
		img.src = this.localAvatarUrl
	}

	private isRemoteInstagramUrl(url: string): boolean {
		return /cdninstagram|fbcdn|scontent/i.test(url)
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
