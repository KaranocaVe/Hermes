import { Card, type CardRootProps } from '@heroui/react'
import clsx from 'clsx'

import styles from '@/shared/ui/HudCard.module.css'

export function HudCard({ className, variant = 'transparent', ...props }: CardRootProps) {
  return <Card {...props} variant={variant} className={clsx(styles.root, className)} />
}

