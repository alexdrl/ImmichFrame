<script lang="ts">
	import * as api from '$lib/index';
	import { onMount } from 'svelte';
	import { configStore } from '$lib/stores/config.store';
	import { clientIdentifierStore } from '$lib/stores/persist.store';

	api.init();

	// The server keeps the KitchenOwl result for KitchenOwlRefreshMinutes, so this poll costs no
	// KitchenOwl call. A short poll also moves the card on when a meal time passes.
	const pollInterval = 2 * 60 * 1000;

	// The same gray as the Todoist and appointments cards (bg-gray-600).
	const cardColor = 'var(--color-gray-600, #4b5563)';

	let kitchenowl: api.KitchenOwlMeals | undefined = $state();
	// The calendar appointments sit at the top right too: this card goes below them.
	let topOffset = $state(0);

	let meals = $derived(kitchenowl?.meals ?? []);
	let visible = $derived(!!kitchenowl?.enabled && (meals.length > 0 || !kitchenowl.hideWhenEmpty));

	// Group by day, in order, so "today" is written once for its lunch and dinner.
	let days = $derived.by(() => {
		const groups: { date: string; daysAhead: number; meals: api.KitchenOwlMeal[] }[] = [];
		for (const meal of meals) {
			const last = groups[groups.length - 1];
			if (last && last.date === meal.date) {
				last.meals.push(meal);
			} else {
				groups.push({ date: meal.date ?? '', daysAhead: meal.daysAhead ?? 0, meals: [meal] });
			}
		}
		return groups;
	});

	let cardStyle = $derived.by(() => {
		const opacity = Math.min(Math.max(kitchenowl?.opacity ?? 90, 0), 100);
		const background = `background-color: color-mix(in oklab, ${cardColor} ${opacity}%, transparent);`;
		return opacity < 50 ? `${background} text-shadow: 0 1px 3px rgb(0 0 0 / 0.8);` : background;
	});

	const labels: Record<string, Record<string, string>> = {
		es: {
			breakfast: 'Desayuno',
			lunch: 'Comida',
			dinner: 'Cena',
			any: 'Comida',
			today: 'Hoy',
			tomorrow: 'Mañana'
		},
		en: {
			breakfast: 'Breakfast',
			lunch: 'Lunch',
			dinner: 'Dinner',
			any: 'Meal',
			today: 'Today',
			tomorrow: 'Tomorrow'
		}
	};

	function locale() {
		return $configStore.language || 'en';
	}

	function label(key: string | null | undefined) {
		const lang = locale().toLowerCase().slice(0, 2);
		return (labels[lang] ?? labels.en)[key ?? 'any'] ?? key ?? '';
	}

	// "lunes 14", from the browser, in the frame's language.
	function dayName(date: string) {
		const [year, month, day] = date.split('-').map(Number);
		const value = new Date(year, month - 1, day);
		try {
			return new Intl.DateTimeFormat(locale(), { weekday: 'long', day: 'numeric' }).format(value);
		} catch {
			return new Intl.DateTimeFormat('en', { weekday: 'long', day: 'numeric' }).format(value);
		}
	}

	function heading(daysAhead: number) {
		if (daysAhead === 0) return label('today');
		if (daysAhead === 1) return label('tomorrow');
		return '';
	}

	function placeBelowAppointments() {
		const other = document.getElementById('appointments');
		topOffset = other ? other.getBoundingClientRect().bottom : 0;
	}

	onMount(() => {
		getMeals();
		const interval = setInterval(() => getMeals(), pollInterval);

		return () => {
			clearInterval(interval);
		};
	});

	async function getMeals() {
		const response = await api.getKitchenOwlMeals({ clientIdentifier: $clientIdentifierStore });
		if (response.status == 200) {
			kitchenowl = response.data;
		}
		placeBelowAppointments();
	}
</script>

{#if visible}
	<div
		id="kitchenowl-meals"
		class="fixed right-0 w-auto z-10 text-white m-5 max-w-[25%] hidden lg:block md:min-w-[15%]"
		style={`top: ${topOffset}px;`}
	>
		{#each days as day (day.date)}
			<div class="mb-2 text-left rounded-xl px-4 py-3" style={cardStyle}>
				<p class="text-xs font-bold uppercase tracking-wide opacity-80 empty:hidden">
					{heading(day.daysAhead)}
				</p>
				<p class="text-lg font-bold leading-tight mb-2 first-letter:uppercase">
					{dayName(day.date)}
				</p>
				{#each day.meals as meal (meal.meal)}
					<p class="text-sm font-semibold opacity-80">{label(meal.meal)}</p>
					<p class="text-base leading-snug mb-1 last:mb-0">{(meal.names ?? []).join(' · ')}</p>
				{/each}
			</div>
		{/each}
	</div>
{/if}
