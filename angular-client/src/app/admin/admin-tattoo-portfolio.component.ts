import { Component, NgModule } from '@angular/core'
import { CommonModule } from '@angular/common'
import { FormsModule, NgModel } from '@angular/forms'
import { RouterLink } from '@angular/router'
import {
	CdkDropList,
	CdkDrag,
	CdkDragDrop,
	moveItemInArray,
	CdkDragPlaceholder,
} from '@angular/cdk/drag-drop'
import { ApiService, TattooPortfolioItem } from '../core/api.service'
import { environment } from '../../environments/environment'

@Component({
	standalone: true,
	imports: [
		CommonModule,
		FormsModule,
		RouterLink,
		CdkDropList,
		CdkDrag,
    CdkDragPlaceholder,
    
	],
	templateUrl: './admin-tattoo-portfolio.component.html',
})
export class AdminTattooPortfolioComponent {
	items: TattooPortfolioItem[] = []
	message = ''
	busy = false

	constructor(private api: ApiService) {
		this.load()
	}

	imageUrl(id: string): string {
		return `${environment.apiBaseUrl}/api/tattoo-portfolio/${id}/image`
	}

	load(): void {
		this.busy = true
		this.api.getAdminTattooPortfolio().subscribe({
			next: (items) => {
				this.items = items
				this.busy = false
			},
			error: () => {
				this.busy = false
				this.message = 'Could not load the portfolio.'
			},
		})
	}

	upload(event: Event): void {
		const input = event.target as HTMLInputElement
		const files = input.files
		if (!files?.length) return
		const data = new FormData()
		for (const file of Array.from(files)) data.append('files', file, file.name)
		this.busy = true
		this.api.uploadTattooPortfolio(data).subscribe({
			next: () => {
				input.value = ''
				this.message = 'Uploaded.'
				this.load()
			},
			error: (error) => {
				this.busy = false
				this.message = error.error?.detail || 'Upload failed.'
			},
		})
	}

	saveCaption(item: TattooPortfolioItem): void {
		this.busy = true
		this.api.updateTattooPortfolioCaption(item.id, item.caption).subscribe({
			next: () => {
				this.busy = false
				this.message = 'Caption saved.'
			},
			error: (error) => {
				this.busy = false
				this.message = error.error?.detail || 'Could not save the caption.'
			},
		})
	}

	onItemDropped(event: CdkDragDrop<TattooPortfolioItem[]>): void {
		if (this.busy) return

		// 1. Move item locally in the array instantly for smooth UI
		moveItemInArray(this.items, event.previousIndex, event.currentIndex)

		// 2. Call your existing backend API to persist the order
		this.busy = true
		this.api.reorderTattooPortfolio(this.items.map((x) => x.id)).subscribe({
			next: () => {
				this.busy = false
				this.message = 'Order saved.'
			},
			error: () => {
				this.busy = false
				this.message = 'Could not save the order.'
				this.load()
			},
		})
	}

	move(index: number, delta: number): void {
		const next = index + delta
		if (next < 0 || next >= this.items.length) return
		const copy = this.items.slice()
		const [item] = copy.splice(index, 1)
		copy.splice(next, 0, item)
		this.items = copy
		this.busy = true
		this.api.reorderTattooPortfolio(copy.map((x) => x.id)).subscribe({
			next: () => {
				this.busy = false
				this.message = 'Order saved.'
			},
			error: () => {
				this.busy = false
				this.message = 'Could not save the order.'
				this.load()
			},
		})
	}

	remove(item: TattooPortfolioItem): void {
		this.busy = true
		this.api.deleteTattooPortfolio(item.id).subscribe({
			next: () => {
				this.message = 'Deleted.'
				this.load()
			},
			error: () => {
				this.busy = false
				this.message = 'Could not delete that photo.'
			},
		})
	}
}
