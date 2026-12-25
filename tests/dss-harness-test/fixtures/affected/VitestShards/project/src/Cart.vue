<script setup lang="ts">
import { ref } from 'vue';

import { Cart } from './cart';

const cart = new Cart();
const count = ref(0);

function add(): void {
  cart.add(1);
  count.value = cart.total();
}
</script>

<template>
  <h3>Cart</h3>
  <p id="count">{{ count }}</p>
  <button @click="add">Add</button>
</template>

<style scoped>
p {
  margin: 0;
}
</style>
