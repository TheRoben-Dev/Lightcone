// The long-press context menu for any tile.
import type { Item } from './api';

class Menu {
  item = $state<Item | null>(null);
  open(item: Item) {
    this.item = item;
  }
  close() {
    this.item = null;
  }
}

export const menu = new Menu();
